import type { Page } from '@playwright/test'
import type { ProjectSummary } from '../src/api/board'
import type { SettingsView, ToolSettings } from '../src/api/settings'
import { openProjectMenu, POLL_MS, projectRow } from './support/board'
import { progress, readBoard, run, settings, workflow } from './support/data'
import { expect, test, type App } from './support/test'

const LONG = 'C:/Users/someone/source/repos/KnowledgeNetwork-Code/KnowledgeNetwork-Code-worktree-for-the-long-path-check'

// Each checkout keeps its own board whatever its place in the list, as on the server.
const CHECKOUTS: Record<string, { number: number; repository: string }> = {
  'C:/kn/one': { number: 1, repository: 'acme/one' },
  'C:/kn/two': { number: 2, repository: 'acme/two' },
  [LONG]: { number: 2, repository: 'acme/two' },
}

const BOARDS: ProjectSummary[] = [
  { id: 'project-1', title: 'Shop board', owner: 'acme', number: 1, layout: 'board', repository: 'acme/one', open: 1 },
  { id: 'project-2', title: 'Second board', owner: 'acme', number: 2, layout: 'board', repository: 'acme/two', open: 2 },
  { id: 'project-7', title: 'Elsewhere', owner: 'beta', number: 7, layout: 'table', repository: null, open: 0 },
]

const viewOf = (homeRepositories: string[]): SettingsView => {
  const usual = settings()

  return {
    ...usual,
    settings: { ...usual.settings, computer: { ...usual.settings.computer, homeRepositories } },
    projects: homeRepositories.map((path) =>
      readBoard({ path, number: CHECKOUTS[path]?.number ?? 9, repository: CHECKOUTS[path]?.repository ?? null }),
    ),
  }
}

/** Serves the computer's list as stored, and stores what a save sends. */
function storeOnComputer(app: App, first: string[]) {
  let stored = first
  app.answer('GET', '/api/board/projects', { json: BOARDS })
  app.answer('GET', '/api/settings', () => ({ json: viewOf(stored) }))
  app.answer('PUT', '/api/settings', (call) => {
    stored = (call.body as ToolSettings).computer.homeRepositories
    return { json: viewOf(stored) }
  })
}

const listed = (page: Page) =>
  page.getByRole('group', { name: "This computer's projects" }).getByRole('menuitemradio')

const addRow = (page: Page) => page.getByRole('menuitem', { name: 'Add a project' })

const folderField = (page: Page) => page.getByRole('textbox', { name: "The project's checkout folder" })

const savedLists = (app: App) =>
  app.sent('PUT', '/api/settings').map((call) => (call.body as ToolSettings).computer.homeRepositories)

test("The menu lists this computer's projects first, in its order, and every other board after them", async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/two', 'C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await expect(listed(page)).toHaveCount(2)
  await expect(listed(page).nth(0)).toContainText('Second board')
  await expect(listed(page).nth(1)).toContainText('Shop board')
  await expect(page.getByText('Other boards', { exact: true })).toBeVisible()
  await expect(projectRow(page, 'Elsewhere')).toBeVisible()
})

test('Dragging a project by its grip saves the new order', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  const grips = page.locator('[data-listed-grip]')
  await grips.nth(1).dragTo(listed(page).nth(0), { targetPosition: { x: 20, y: 4 } })

  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/two', 'C:/kn/one']])
  await expect(listed(page).nth(0)).toContainText('Second board')
})

test('Alt+Up moves the focused project up, saves, and keeps the keyboard on it', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/two', 'C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(1).focus()
  await page.keyboard.press('Alt+ArrowUp')

  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/one', 'C:/kn/two']])
  await expect(listed(page).nth(0)).toContainText('Shop board')
  await expect(listed(page).nth(0)).toBeFocused()
})

test('Adding a checkout folder saves it at the end of the list', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await addRow(page).click()
  await page.getByRole('textbox', { name: "The project's checkout folder" }).fill('C:/kn/two')
  await page.keyboard.press('Enter')

  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/one', 'C:/kn/two']])
  await expect(listed(page)).toHaveCount(2)
  await expect(page.getByRole('textbox', { name: "The project's checkout folder" })).toHaveCount(0)
})

test('A refused add says why and keeps the folder in the field', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one'])
  app.answer('PUT', '/api/settings', { status: 400, json: { error: 'C:/nowhere is not a git checkout.' } })
  await app.open()
  await openProjectMenu(page)

  await addRow(page).click()
  const field = page.getByRole('textbox', { name: "The project's checkout folder" })
  await field.fill('C:/nowhere')
  await page.keyboard.press('Enter')

  await expect(page.getByRole('alert')).toHaveText('C:/nowhere is not a git checkout.')
  await expect(field).toHaveValue('C:/nowhere')
  await expect(listed(page)).toHaveCount(1)
})

test('Removing a project asks first, then takes it off the list', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Remove Second board from this computer' }).click()
  const question = page.getByRole('alertdialog', { name: 'Remove Second board' })
  await expect(question).toContainText('The folder and the GitHub board are not touched.')
  expect(savedLists(app)).toEqual([])

  await question.getByRole('button', { name: 'Remove', exact: true }).click()

  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/one']])
  await expect(listed(page)).toHaveCount(1)
})

test('A project with a run under way cannot be removed, and the menu says why', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  app.runs = [run('Working', progress(workflow(), 0), { repository: 'acme/one' })]
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Remove Shop board from this computer' }).click()

  await expect(page.getByRole('alert')).toHaveText(
    'A run on acme/one is still under way. Remove the project once it has ended.',
  )
  await expect(page.getByRole('alertdialog')).toHaveCount(0)
  await app.settle()
  expect(savedLists(app)).toEqual([])
})

test('The Settings page follows a removal made in the menu and keeps its unsaved edits', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open('/settings?tab=computer')

  await expect(page.getByRole('textbox', { name: 'Project 2 checkout' })).toHaveValue('C:/kn/two')
  await page.getByRole('textbox', { name: 'Name', exact: true }).fill('Renamed')

  await openProjectMenu(page)
  await page.getByRole('button', { name: 'Remove Second board from this computer' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Remove', exact: true }).click()

  await expect(page.getByRole('textbox', { name: 'Project 2 checkout' })).toHaveCount(0)
  await expect(page.getByRole('textbox', { name: 'Name', exact: true })).toHaveValue('Renamed')
})

test('Home, End and the arrow keys in the folder field keep the keyboard in the field', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await addRow(page).click()
  await folderField(page).fill('C:/kn/two')
  for (const key of ['Home', 'End', 'ArrowUp', 'ArrowDown']) {
    await page.keyboard.press(key)
    await expect(folderField(page)).toBeFocused()
  }
})

test('The arrow keys reach Add a project, and Enter opens its field', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(0).focus()
  await page.keyboard.press('ArrowDown')
  await expect(addRow(page)).toBeFocused()

  await page.keyboard.press('Enter')
  await expect(folderField(page)).toBeFocused()
})

test('Delete on a project asks first with Keep focused, and Escape goes back to the row', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(1).focus()
  await page.keyboard.press('Delete')
  const question = page.getByRole('alertdialog', { name: 'Remove Second board' })
  await expect(question.getByRole('button', { name: 'Keep' })).toBeFocused()

  await page.keyboard.press('Escape')
  await expect(question).toHaveCount(0)
  await expect(listed(page).nth(1)).toBeFocused()
  expect(savedLists(app)).toEqual([])
})

test('Alt+Down moves the focused project down', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(0).focus()
  await page.keyboard.press('Alt+ArrowDown')

  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/two', 'C:/kn/one']])
  await expect(listed(page).nth(1)).toContainText('Shop board')
  await expect(listed(page).nth(1)).toBeFocused()
})

test('A refused move draws the old order back and says why', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  app.answer('PUT', '/api/settings', { status: 400, json: { error: 'The settings file could not be written.' } })
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(1).focus()
  await page.keyboard.press('Alt+ArrowUp')

  await expect(page.getByRole('alert')).toHaveText('The settings file could not be written.')
  await expect(listed(page).nth(0)).toContainText('Shop board')
  await expect(listed(page).nth(1)).toContainText('Second board')
})

test('A list saved on the Settings page shows in the menu', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open('/settings?tab=computer')

  await page.getByRole('button', { name: 'Remove project 2' }).click()
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect.poll(() => savedLists(app)).toEqual([['C:/kn/one']])

  await openProjectMenu(page)
  await expect(listed(page)).toHaveCount(1)
})

test('Unsaved changes to the list on the Settings page give way to a menu change, and the page says so', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open('/settings?tab=computer')

  await page.getByRole('button', { name: 'Add a project' }).click()
  await expect(page.getByRole('textbox', { name: 'Project 3 checkout' })).toBeVisible()

  await openProjectMenu(page)
  await page.getByRole('button', { name: 'Remove Second board from this computer' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Remove', exact: true }).click()

  await expect(page.getByText('The projects changed in the side menu')).toBeVisible()
  await expect(page.getByRole('textbox', { name: 'Project 2 checkout' })).toHaveCount(0)
})

test('Removing a project hands the keyboard to the next one', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await listed(page).nth(0).focus()
  await page.keyboard.press('Delete')
  await page.getByRole('alertdialog').getByRole('button', { name: 'Remove', exact: true }).click()

  await expect(listed(page)).toHaveCount(1)
  await expect(listed(page).nth(0)).toContainText('Second board')
  await expect(listed(page).nth(0)).toBeFocused()
})

test('A refused removal keeps the question open with Keep focused', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  app.answer('PUT', '/api/settings', { status: 400, json: { error: 'The settings file could not be written.' } })
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Remove Second board from this computer' }).click()
  const question = page.getByRole('alertdialog', { name: 'Remove Second board' })
  await question.getByRole('button', { name: 'Remove', exact: true }).click()

  await expect(page.getByRole('alert')).toHaveText('The settings file could not be written.')
  await expect(question.getByRole('button', { name: 'Keep' })).toBeFocused()
})

test('A run that starts while the question is open stops the removal', async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Remove Shop board from this computer' }).click()
  const question = page.getByRole('alertdialog', { name: 'Remove Shop board' })
  await expect(question).toBeVisible()

  app.runs = [run('Working', progress(workflow(), 0), { repository: 'acme/one' })]
  await page.clock.runFor(POLL_MS)
  await expect.poll(() => app.sent('GET', '/api/runs').length).toBeGreaterThan(1)
  await question.getByRole('button', { name: 'Remove', exact: true }).click()

  await expect(page.getByRole('alert')).toHaveText(
    'A run on acme/one is still under way. Remove the project once it has ended.',
  )
  await expect(listed(page).nth(0)).toBeFocused()
  await app.settle()
  expect(savedLists(app)).toEqual([])
})

/** Stands in for the clipboard, keeping what was written; `refuse` makes every write fail as a browser may. */
const recordClipboard = (page: Page, refuse = false) =>
  page.addInitScript((refused) => {
    const copied: string[] = []
    Object.assign(window, { copied })
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: {
        writeText: (text: string) => (refused ? Promise.reject(new Error('denied')) : (copied.push(text), Promise.resolve())),
      },
    })
  }, refuse)

const copyNote = (page: Page) => page.getByRole('group', { name: "This computer's projects" }).getByRole('status')

const copied = (page: Page) => page.evaluate(() => (window as unknown as { copied: string[] }).copied)

test("Each of this computer's projects names its board's address and how many of its items are open", async ({ page, app }) => {
  storeOnComputer(app, ['C:/kn/one', 'C:/kn/two'])
  await app.open()
  await openProjectMenu(page)

  await expect(listed(page).nth(0)).toContainText('acme/projects/1')
  await expect(listed(page).nth(0)).toContainText('1 open')
  await expect(listed(page).nth(1)).toContainText('acme/projects/2')
  await expect(listed(page).nth(1)).toContainText('2 open')
})

test("A long folder path, and its board's address, are drawn whole inside the menu, not cut", async ({ page, app }) => {
  storeOnComputer(app, [LONG])
  await app.open()
  await openProjectMenu(page)

  const folder = listed(page).nth(0).locator('[data-listed-folder]')
  await expect(folder).toHaveText(LONG)
  expect(await folder.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true)
  // The board's address above it is not cut either.
  const address = listed(page).nth(0).getByText('acme/projects/2')
  expect(await address.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true)
  const [box, menu] = [await folder.boundingBox(), await page.locator('[data-project-menu]').boundingBox()]
  expect(box!.x + box!.width).toBeLessThanOrEqual(menu!.x + menu!.width)
})

test("The copy button, and Ctrl+C on a project, copy its whole folder path and say so", async ({ page, app }) => {
  await recordClipboard(page)
  storeOnComputer(app, [LONG, 'C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Copy the folder path of Second board' }).click()
  await expect.poll(() => copied(page)).toEqual([LONG])
  await expect(copyNote(page)).toHaveText('Copied the folder path of Second board.')

  await listed(page).nth(1).focus()
  await page.keyboard.press('Control+c')
  await expect.poll(() => copied(page)).toEqual([LONG, 'C:/kn/one'])
  await expect(copyNote(page)).toHaveText('Copied the folder path of Shop board.')
})

test('A copy the browser refuses says where else the path can be copied from', async ({ page, app }) => {
  await recordClipboard(page, true)
  storeOnComputer(app, ['C:/kn/one'])
  await app.open()
  await openProjectMenu(page)

  await page.getByRole('button', { name: 'Copy the folder path of Shop board' }).click()

  await expect(page.getByRole('alert')).toHaveText(
    'The folder path could not be copied. It is also on the Settings page, under This computer.',
  )
})
