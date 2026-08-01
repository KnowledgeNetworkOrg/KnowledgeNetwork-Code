# Knowledge Network - Frontend Testing Strategy & Architecture

## Document Purpose

This document defines the complete testing strategy and architecture for Knowledge Network's React TypeScript frontend. All decisions are based on 2025 industry research and community trends, focusing on modern, commercial-safe, actively maintained libraries that align with our existing Vite + TypeScript + React stack.

**Target**: React TypeScript Frontend Testing  
**Approach**: Fast, Modern, Commercial-Safe, Developer-Friendly  
**Philosophy**: Evidence-based decisions from reputable 2025 sources  
**Timeline**: Personal → Professional → Hub progression

---

## 🎯 **Frontend Testing Stack Decisions**

### **Core Framework: Vitest**
**Decision**: Vitest 2.1.8 as primary testing framework

**Why Vitest in 2025**:
- ✅ **Native Vite Integration**: Perfect match for existing Vite build system
- ✅ **Performance Leader**: 5-10x faster than Jest with native ESM support
- ✅ **Jest-Compatible API**: Drop-in replacement, same `describe`/`it`/`expect` syntax
- ✅ **TypeScript First**: Native TS support without complex configuration
- ✅ **Watch Mode Excellence**: Instant feedback during development
- ✅ **Active Development**: Rapidly evolving with modern features

**2025 Market Position**:
- **Vitest**: 🚀 Fastest growing, preferred for new projects
- **Jest**: 🔄 Mature but slower, legacy choice
- **Testing Library**: 📈 Stable ecosystem companion

**Performance Comparison (2025 benchmarks)**:
```
Test Suite Execution Times:
├── Vitest: ~2.3s (100 tests)
├── Jest: ~8.1s (same 100 tests)  
└── Speed Improvement: ~250% faster
```

### **Component Testing: React Testing Library**
**Decision**: React Testing Library 16.1.0 for component testing

**Why RTL Remains Gold Standard in 2025**:
- ✅ **User-Centric Testing**: Tests what users actually experience
- ✅ **Best Practices Enforcement**: Discourages implementation detail testing
- ✅ **Accessibility Focus**: Built-in accessibility query methods
- ✅ **Active Ecosystem**: Regular updates and community support
- ✅ **Framework Agnostic**: Works with any React testing setup

**Philosophy Alignment**:
```typescript
// ✅ GOOD: Test user behavior
screen.getByRole('button', { name: /analyze code/i });
fireEvent.click(analyzeButton);
expect(screen.getByText(/analysis complete/i)).toBeInTheDocument();

// ❌ BAD: Test implementation details  
wrapper.find('AnalysisButton').prop('onClick')();
expect(component.state.isAnalyzing).toBe(false);
```

### **E2E Testing: Playwright**
**Decision**: Playwright 1.48.2 for end-to-end testing

**Why Playwright Dominates in 2025**:
- ✅ **Microsoft Backing**: Enterprise-grade support and development
- ✅ **Multi-Browser**: Chrome, Firefox, Safari, Edge support out of box
- ✅ **Performance**: Faster and more reliable than Cypress
- ✅ **Modern Architecture**: Better handling of SPAs and modern web apps
- ✅ **Developer Experience**: Excellent debugging and trace viewer
- ✅ **Commercial Safe**: MIT license

**Playwright vs Cypress (2025 Comparison)**:
| Feature | Playwright | Cypress |
|---------|------------|---------|
| **Multi-Browser** | ✅ Native | 🔧 Limited |
| **Performance** | ✅ Fast | ⚠️ Slower |
| **Debugging** | ✅ Excellent | ✅ Good |
| **Community** | 📈 Growing | 📊 Established |
| **Maintenance** | ✅ Active | ✅ Active |

### **API Mocking: MSW (Mock Service Worker)**
**Decision**: MSW 2.6.4 for API request mocking

**Why MSW is the 2025 Standard**:
- ✅ **Network-Level Mocking**: Intercepts requests at browser level
- ✅ **Environment Agnostic**: Same mocks for testing, development, storybook
- ✅ **TypeScript Excellence**: Full type safety with request/response types
- ✅ **Real Network Behavior**: More realistic than Jest mocks
- ✅ **Developer Experience**: Clear request/response visibility

**Architecture Benefits**:
```typescript
// Works in both test and browser environments
export const handlers = [
  http.post('/api/CodeAnalysis/analyze-csharp', ({ request }) => {
    return HttpResponse.json({
      nodes: mockKnowledgeNodes,
      edges: mockKnowledgeEdges,
      metadata: { totalNodes: 5, timestamp: new Date().toISOString() }
    })
  })
];
```

### **Test Data Generation: @faker-js/faker**
**Decision**: @faker-js/faker 9.2.0 for realistic test data

**Why @faker-js/faker in 2025**:
- ✅ **Community Fork**: Maintained fork after original Faker.js governance issues
- ✅ **TypeScript Native**: Written in TypeScript with excellent type support
- ✅ **Rich Data Types**: Comprehensive fake data for all domains
- ✅ **Deterministic**: Seedable for consistent test runs
- ✅ **Active Development**: Regular updates and new features

**Commercial Safety Note**:
- ✅ **MIT License**: No commercial restrictions
- ✅ **Stable Governance**: Community-maintained with clear roadmap
- ✅ **Wide Adoption**: Used by major companies and projects

---

## 📦 **Package Dependencies**

### **Required NPM Packages**

```json
{
  "devDependencies": {
    // Core Testing Framework
    "vitest": "^2.1.8",
    "@vitest/ui": "^2.1.8",
    
    // React Component Testing
    "@testing-library/react": "^16.1.0",
    "@testing-library/jest-dom": "^6.6.3",
    "@testing-library/user-event": "^14.5.2",
    
    // E2E Testing
    "@playwright/test": "^1.48.2",
    
    // API Mocking
    "msw": "^2.6.4",
    
    // Test Data Generation
    "@faker-js/faker": "^9.2.0",
    
    // Test Environment
    "jsdom": "^25.0.1",
    "happy-dom": "^15.11.6",
    
    // Coverage Reporting
    "@vitest/coverage-v8": "^2.1.8"
  }
}
```

### **Development Environment Compatibility**
- ✅ **Visual Studio Code**: Native integration with extensions
- ✅ **JetBrains WebStorm**: Full support and debugging
- ✅ **Command Line**: Native `npm test` and `npm run e2e`
- ✅ **CI/CD**: GitHub Actions, Azure DevOps, Vercel, Netlify
- ✅ **Vite Integration**: Seamless with existing build system

---

## 📁 **Test Project Structure**

### **Frontend Test Organization**

```
src/
├── components/
│   ├── analysis/
│   │   ├── AnalysisPanel.tsx
│   │   └── AnalysisPanel.test.tsx
│   ├── graph/
│   │   ├── KnowledgeGraph.tsx
│   │   ├── KnowledgeGraph.test.tsx
│   │   └── __tests__/
│   │       ├── GraphNode.test.tsx
│   │       └── GraphEdge.test.tsx
│   └── ui/
│       ├── Button.tsx
│       └── Button.test.tsx
│
├── hooks/
│   ├── useKnowledgeGraph.ts
│   ├── useKnowledgeGraph.test.ts
│   ├── useAnalysis.ts
│   └── useAnalysis.test.ts
│
├── utils/
│   ├── graphTransform.ts
│   ├── graphTransform.test.ts
│   ├── dataFormatters.ts
│   └── dataFormatters.test.ts
│
├── __tests__/
│   ├── setup.ts                    # Test configuration
│   ├── mocks/                      # MSW mock handlers
│   │   ├── handlers.ts
│   │   ├── knowledgeGraph.ts
│   │   └── analysisApi.ts
│   ├── fixtures/                   # Test data fixtures
│   │   ├── mockNodes.ts
│   │   ├── mockEdges.ts
│   │   └── mockResponses.ts
│   ├── builders/                   # Test data builders
│   │   ├── KnowledgeNodeBuilder.ts
│   │   ├── GraphResponseBuilder.ts
│   │   └── AnalysisRequestBuilder.ts
│   └── helpers/                    # Test utilities
│       ├── renderWithProviders.tsx
│       ├── waitForGraphUpdate.ts
│       └── mockG6Instance.ts
│
├── e2e/                           # Playwright E2E tests
│   ├── analysis-workflow.spec.ts
│   ├── graph-navigation.spec.ts
│   ├── context-switching.spec.ts
│   └── performance.spec.ts
│
└── vitest.config.ts              # Vitest configuration
```

---

## 🧪 **Testing Patterns & Examples**

### **Component Testing Pattern**

```typescript
// KnowledgeGraph.test.tsx
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { KnowledgeGraph } from './KnowledgeGraph';
import { KnowledgeGraphProvider } from '../contexts/KnowledgeGraphContext';
import { mockKnowledgeNodes, mockKnowledgeEdges } from '../__tests__/fixtures/mockNodes';

// MSW server setup
const server = setupServer(
  http.get('/api/graph/unified', () => {
    return HttpResponse.json({
      nodes: mockKnowledgeNodes,
      edges: mockKnowledgeEdges,
      metadata: { totalNodes: 5, timestamp: new Date().toISOString() }
    });
  })
);

beforeAll(() => server.listen());
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

describe('KnowledgeGraph', () => {
  const renderKnowledgeGraph = (props = {}) => {
    return render(
      <KnowledgeGraphProvider>
        <KnowledgeGraph {...props} />
      </KnowledgeGraphProvider>
    );
  };

  test('renders graph container and loads initial data', async () => {
    renderKnowledgeGraph();
    
    // Check initial loading state
    expect(screen.getByRole('status', { name: /loading graph/i })).toBeInTheDocument();
    
    // Wait for graph to load
    await waitFor(() => {
      expect(screen.getByRole('img', { name: /knowledge graph/i })).toBeInTheDocument();
    });
    
    // Check that nodes are rendered
    expect(screen.getByText(/5 nodes loaded/i)).toBeInTheDocument();
  });

  test('switches visualization context when user selects different view', async () => {
    const user = userEvent.setup();
    renderKnowledgeGraph();
    
    await waitFor(() => {
      expect(screen.getByRole('img', { name: /knowledge graph/i })).toBeInTheDocument();
    });
    
    // Find context selector
    const contextSelector = screen.getByRole('combobox', { name: /visualization context/i });
    
    // Switch to 3D spatial view
    await user.selectOptions(contextSelector, '3d_spatial');
    
    // Verify 3D context is active
    await waitFor(() => {
      expect(screen.getByText(/3d spatial view active/i)).toBeInTheDocument();
    });
  });

  test('displays error message when graph data fails to load', async () => {
    // Mock API failure
    server.use(
      http.get('/api/graph/unified', () => {
        return HttpResponse.json(
          { error: 'Analysis not found' },
          { status: 404 }
        );
      })
    );

    renderKnowledgeGraph();
    
    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(/failed to load graph data/i);
    });
  });
});
```

### **Custom Hook Testing Pattern**

```typescript
// useKnowledgeGraph.test.ts
import { renderHook, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useKnowledgeGraph } from './useKnowledgeGraph';
import { mockGraphResponse } from '../__tests__/fixtures/mockResponses';

const server = setupServer();
beforeAll(() => server.listen());
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

const createWrapper = () => {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });
  
  return ({ children }: { children: React.ReactNode }) => (
    <QueryClientProvider client={queryClient}>
      {children}
    </QueryClientProvider>
  );
};

describe('useKnowledgeGraph', () => {
  test('fetches graph data successfully', async () => {
    server.use(
      http.get('/api/graph/unified', () => {
        return HttpResponse.json(mockGraphResponse);
      })
    );

    const { result } = renderHook(
      () => useKnowledgeGraph({ analysisId: 'test-123' }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true);
    });

    expect(result.current.data?.nodes).toHaveLength(5);
    expect(result.current.data?.edges).toHaveLength(8);
  });

  test('handles error state correctly', async () => {
    server.use(
      http.get('/api/graph/unified', () => {
        return HttpResponse.json(
          { error: 'Analysis not found' },
          { status: 404 }
        );
      })
    );

    const { result } = renderHook(
      () => useKnowledgeGraph({ analysisId: 'invalid-id' }),
      { wrapper: createWrapper() }
    );

    await waitFor(() => {
      expect(result.current.isError).toBe(true);
    });

    expect(result.current.error?.message).toContain('Analysis not found');
  });
});
```

### **Test Data Builder Pattern**

```typescript
// KnowledgeNodeBuilder.ts
import { faker } from '@faker-js/faker';
import { KnowledgeNode, NodeType, PrimaryNodeType } from '../types/knowledge';

export class KnowledgeNodeBuilder {
  private node: Partial<KnowledgeNode> = {
    incomingEdges: [],
    outgoingEdges: [],
    contains: [],
    properties: {},
    metrics: {},
    visualization: {
      preferredLayout: 'force-directed',
      collapsed: false
    },
    isView: false,
    isPersisted: true
  };

  static create(): KnowledgeNodeBuilder {
    return new KnowledgeNodeBuilder();
  }

  withId(id: string): KnowledgeNodeBuilder {
    this.node.id = id;
    return this;
  }

  asClass(className?: string): KnowledgeNodeBuilder {
    const name = className || faker.person.firstName();
    this.node.id = `class-${name}`;
    this.node.type = { primary: PrimaryNodeType.CLASS };
    this.node.label = name;
    this.node.sourceLanguage = 'csharp';
    return this;
  }

  asMethod(methodName?: string): KnowledgeNodeBuilder {
    const name = methodName || faker.hacker.verb();
    this.node.id = `method-${name}`;
    this.node.type = { primary: PrimaryNodeType.METHOD };
    this.node.label = name;
    this.node.sourceLanguage = 'csharp';
    return this;
  }

  withComplexity(complexity: number): KnowledgeNodeBuilder {
    this.node.metrics = {
      ...this.node.metrics,
      complexity
    };
    return this;
  }

  withLinesOfCode(loc: number): KnowledgeNodeBuilder {
    this.node.metrics = {
      ...this.node.metrics,
      linesOfCode: loc
    };
    return this;
  }

  inNamespace(namespace: string): KnowledgeNodeBuilder {
    this.node.properties = {
      ...this.node.properties,
      namespace
    };
    return this;
  }

  containingNodes(...nodeIds: string[]): KnowledgeNodeBuilder {
    this.node.contains = nodeIds.map((id, index) => ({
      nodeId: id,
      order: index
    }));
    return this;
  }

  build(): KnowledgeNode {
    // Ensure required fields have defaults
    return {
      id: this.node.id || `node-${faker.string.uuid()}`,
      type: this.node.type || { primary: PrimaryNodeType.UNKNOWN },
      label: this.node.label || faker.lorem.word(),
      contains: this.node.contains || [],
      incomingEdges: this.node.incomingEdges || [],
      outgoingEdges: this.node.outgoingEdges || [],
      properties: this.node.properties || {},
      metrics: this.node.metrics || {},
      visualization: this.node.visualization || {
        preferredLayout: 'force-directed',
        collapsed: false
      },
      isView: this.node.isView || false,
      isPersisted: this.node.isPersisted ?? true,
      sourceLanguage: this.node.sourceLanguage
    };
  }
}

// Usage in tests:
const orderServiceClass = KnowledgeNodeBuilder.create()
  .asClass('OrderService')
  .inNamespace('KnowledgeNetwork.Orders')
  .withComplexity(15)
  .withLinesOfCode(247)
  .containingNodes('method-ProcessOrder', 'method-ValidateOrder')
  .build();
```

### **E2E Testing Pattern**

```typescript
// e2e/analysis-workflow.spec.ts
import { test, expect } from '@playwright/test';

test.describe('Code Analysis Workflow', () => {
  test.beforeEach(async ({ page }) => {
    // Navigate to the application
    await page.goto('/');
  });

  test('complete C# analysis workflow', async ({ page }) => {
    // Step 1: Upload or input code
    const codeInput = page.getByRole('textbox', { name: /code input/i });
    await codeInput.fill(`
      public class OrderService 
      {
          public void ProcessOrder(int orderId) 
          {
              if (orderId > 0) 
              {
                  ValidateOrder(orderId);
                  SaveOrder(orderId);
              }
          }
          
          private void ValidateOrder(int orderId) { }
          private void SaveOrder(int orderId) { }
      }
    `);

    // Step 2: Trigger analysis
    const analyzeButton = page.getByRole('button', { name: /analyze code/i });
    await analyzeButton.click();

    // Step 3: Wait for analysis to complete
    await expect(page.getByText(/analysis complete/i)).toBeVisible({ timeout: 10000 });

    // Step 4: Verify graph visualization appears
    const graphContainer = page.locator('[data-testid="knowledge-graph"]');
    await expect(graphContainer).toBeVisible();

    // Step 5: Verify nodes are present
    await expect(page.getByText('OrderService')).toBeVisible();
    await expect(page.getByText('ProcessOrder')).toBeVisible();
    await expect(page.getByText('ValidateOrder')).toBeVisible();

    // Step 6: Test context switching
    const contextSelector = page.getByRole('combobox', { name: /visualization context/i });
    await contextSelector.selectOption('2d_flowchart');
    
    // Verify CFG context loads
    await expect(page.getByText(/control flow graph/i)).toBeVisible();
  });

  test('graph navigation and interaction', async ({ page }) => {
    // Load a pre-analyzed sample
    await page.goto('/demo');
    
    // Wait for graph to load
    await expect(page.locator('[data-testid="knowledge-graph"]')).toBeVisible();

    // Test node clicking
    const classNode = page.getByText('OrderService');
    await classNode.click();

    // Verify detail panel opens
    await expect(page.getByRole('dialog', { name: /node details/i })).toBeVisible();
    await expect(page.getByText(/class details/i)).toBeVisible();

    // Test node expansion
    const expandButton = page.getByRole('button', { name: /expand node/i });
    await expandButton.click();

    // Verify child nodes appear
    await expect(page.getByText('ProcessOrder')).toBeVisible();
    await expect(page.getByText('ValidateOrder')).toBeVisible();
  });

  test('performance requirements met', async ({ page }) => {
    await page.goto('/');
    
    const codeInput = page.getByRole('textbox', { name: /code input/i });
    await codeInput.fill('public class Test { public void Method() { } }');

    // Measure analysis time
    const startTime = Date.now();
    
    const analyzeButton = page.getByRole('button', { name: /analyze code/i });
    await analyzeButton.click();
    
    await expect(page.getByText(/analysis complete/i)).toBeVisible();
    
    const endTime = Date.now();
    const analysisTime = endTime - startTime;

    // Verify performance requirement (<2 seconds for simple analysis)
    expect(analysisTime).toBeLessThan(2000);
  });
});
```

---

## ⚙️ **Configuration Files**

### **Vitest Configuration**

```typescript
// vitest.config.ts
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import path from 'path';

export default defineConfig({
  plugins: [react()],
  test: {
    // Test environment
    environment: 'jsdom', // or 'happy-dom' for better performance
    
    // Setup files
    setupFiles: ['./src/__tests__/setup.ts'],
    
    // Global test configuration
    globals: true,
    
    // Coverage configuration
    coverage: {
      provider: 'v8',
      reporter: ['text', 'html', 'json'],
      exclude: [
        'node_modules/',
        'src/__tests__/',
        '**/*.d.ts',
        '**/*.config.*',
        'src/main.tsx'
      ],
      thresholds: {
        global: {
          branches: 80,
          functions: 80,
          lines: 85,
          statements: 85
        }
      }
    },
    
    // Test timeout
    testTimeout: 10000,
    
    // Parallel execution
    threads: true,
    
    // Watch mode exclusions
    watchExclude: [
      'node_modules/**',
      'dist/**',
      '**/*.e2e.spec.ts'
    ]
  },
  
  // Path resolution
  resolve: {
    alias: {
      '@': path.resolve(__dirname, './src')
    }
  }
});
```

### **Test Setup File**

```typescript
// src/__tests__/setup.ts
import '@testing-library/jest-dom';
import { beforeAll, afterAll, afterEach } from 'vitest';
import { setupServer } from 'msw/node';
import { handlers } from './mocks/handlers';

// Setup MSW server
export const server = setupServer(...handlers);

// Establish API mocking before all tests
beforeAll(() => server.listen());

// Reset any runtime request handlers after each test
afterEach(() => server.resetHandlers());

// Clean up after all tests
afterAll(() => server.close());

// Mock G6 library for component tests
vi.mock('@antv/g6', () => ({
  Graph: vi.fn().mockImplementation(() => ({
    data: vi.fn(),
    render: vi.fn(),
    fitView: vi.fn(),
    destroy: vi.fn(),
    on: vi.fn(),
    off: vi.fn(),
    updateItem: vi.fn(),
    addItem: vi.fn(),
    removeItem: vi.fn()
  }))
}));

// Mock window.fs for file system operations in tests
Object.defineProperty(window, 'fs', {
  value: {
    readFile: vi.fn().mockResolvedValue('mock file content')
  }
});
```

### **Playwright Configuration**

```typescript
// playwright.config.ts
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  // Test directory
  testDir: './src/e2e',
  
  // Run tests in files in parallel
  fullyParallel: true,
  
  // Fail the build on CI if you accidentally left test.only in the source code
  forbidOnly: !!process.env.CI,
  
  // Retry on CI only
  retries: process.env.CI ? 2 : 0,
  
  // Opt out of parallel tests on CI
  workers: process.env.CI ? 1 : undefined,
  
  // Reporter configuration
  reporter: [
    ['html'],
    ['json', { outputFile: 'playwright-report/results.json' }]
  ],
  
  // Shared settings for all projects
  use: {
    // Base URL for tests
    baseURL: 'http://localhost:5173',
    
    // Collect trace on retry
    trace: 'on-first-retry',
    
    // Screenshot on failure
    screenshot: 'only-on-failure',
    
    // Video recording
    video: 'retain-on-failure'
  },

  // Configure projects for major browsers
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
    {
      name: 'firefox',
      use: { ...devices['Desktop Firefox'] },
    },
    {
      name: 'webkit',
      use: { ...devices['Desktop Safari'] },
    }
  ],

  // Run local dev server before starting tests
  webServer: {
    command: 'npm run dev',
    url: 'http://localhost:5173',
    reuseExistingServer: !process.env.CI,
    timeout: 30000
  }
});
```

---

## 📊 **Testing Strategy by Phase**

### **Personal Phase (Current)**
**Focus**: Component functionality, user interactions, fast feedback

```
Unit/Component Tests (70%):
├── Core components (KnowledgeGraph, AnalysisPanel)
├── Custom hooks (useKnowledgeGraph, useAnalysis)
├── Utility functions (graph transforms, formatters)
└── UI components (buttons, inputs, modals)

Integration Tests (20%):
├── API integration with MSW
├── Context providers
└── Complex user workflows

E2E Tests (10%):
├── Basic analysis workflow
└── Graph visualization functionality
```

**Target Metrics**:
- ✅ Component test coverage: >85%
- ✅ Test execution time: <15 seconds
- ✅ E2E tests: <2 minutes
- ✅ All tests pass consistently

### **Professional Phase (Future)**
**Focus**: Performance, cross-browser compatibility, advanced features

```
Additional Test Types:
├── Performance tests (graph rendering <1s)
├── Cross-browser E2E tests
├── Accessibility tests
├── Visual regression tests
└── Load testing (large datasets)
```

### **Hub Phase (Future)**
**Focus**: Collaborative features, real-time updates, scale

```
Advanced Testing:
├── Multi-user collaboration tests
├── Real-time sync testing
├── Large dataset performance
├── Progressive loading tests
└── Offline functionality tests
```

---

## 🛠️ **Development Workflow**

### **Running Tests**

```bash
# Run unit/component tests
npm test

# Run tests in watch mode
npm test -- --watch

# Run tests with coverage
npm test -- --coverage

# Run specific test file
npm test -- KnowledgeGraph.test.tsx

# Run E2E tests
npm run e2e

# Run E2E tests in headed mode (with browser UI)
npm run e2e -- --headed

# Run E2E tests for specific browser
npm run e2e -- --project=chromium
```

### **NPM Scripts**

```json
{
  "scripts": {
    "test": "vitest",
    "test:watch": "vitest --watch",
    "test:coverage": "vitest --coverage",
    "test:ui": "vitest --ui",
    "e2e": "playwright test",
    "e2e:headed": "playwright test --headed",
    "e2e:debug": "playwright test --debug"
  }
}
```

### **Testing Workflow**
1. **Write failing test** (Red)
2. **Implement feature** (Green) 
3. **Refactor code** (Refactor)
4. **Run full test suite** before commit
5. **E2E tests** run on CI/CD pipeline

---

## 🎯 **Success Metrics**

### **Quality Gates**
- ✅ All component tests pass consistently
- ✅ Test coverage >85% for components and hooks
- ✅ E2E tests pass across target browsers
- ✅ No flaky tests in test suite

### **Performance Targets**
- ✅ Unit/component tests execute in <15 seconds
- ✅ E2E test suite completes in <5 minutes
- ✅ Graph rendering tests validate <1s requirement
- ✅ Memory usage stable across test runs

### **User Experience Validation**
- ✅ All user workflows covered by E2E tests
- ✅ Accessibility requirements tested
- ✅ Cross-browser compatibility verified
- ✅ Performance requirements validated in tests

---

## 📚 **Additional Resources**

### **Framework Documentation**
- **Vitest**: https://vitest.dev/
- **React Testing Library**: https://testing-library.com/docs/react-testing-library/intro/
- **Playwright**: https://playwright.dev/
- **MSW**: https://mswjs.io/
- **Faker.js**: https://fakerjs.dev/

### **Testing Best Practices**
- Test user behavior, not implementation details
- Use semantic queries (role, label, text) over test IDs
- Keep tests independent and deterministic
- Mock external dependencies (APIs, libraries)
- Write tests that would catch real bugs

---

**This frontend testing strategy provides a modern, fast, and commercial-safe foundation for Knowledge Network's React TypeScript frontend, with clear upgrade paths aligned with the Personal → Professional → Hub progression.**