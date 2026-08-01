# Live File System Watcher - Technical Implementation

## Event Processing Architecture

### Main Process (src/electron/main.ts)
```typescript
// Chokidar watcher with comprehensive event handling
currentWatcher.on('add', async (filePath) => {
  const fileInfo = await getFileSystemInfo(filePath)
  if (fileInfo && mainWindow && !mainWindow.isDestroyed()) {
    mainWindow.webContents.send('fs:fileAdded', {
      type: 'add',
      path: filePath,
      node: fileInfo,
      parentPath: path.dirname(filePath),
      timestamp: new Date().toISOString()
    })
  }
})
```

**Events Supported:**
- `fs:fileAdded` - File creation
- `fs:fileChanged` - File modification  
- `fs:fileRemoved` - File deletion
- `fs:directoryAdded` - Directory creation
- `fs:directoryRemoved` - Directory deletion
- `fs:ready` - Watcher initialization complete
- `fs:error` - Error conditions

### Preload Script (src/electron/preload.ts)
```typescript
// Secure IPC bridge using contextBridge
fileSystem: {
  onFileChange: (callback: (data: any) => void) => {
    const unifiedHandler = (_event: Electron.IpcRendererEvent, data: any) => {
      callback({ ...data, type: data.type || 'unknown' })
    }
    
    ipcRenderer.on('fs:fileAdded', unifiedHandler)
    ipcRenderer.on('fs:fileChanged', unifiedHandler)  
    ipcRenderer.on('fs:fileRemoved', unifiedHandler)
    ipcRenderer.on('fs:directoryAdded', unifiedHandler)
    ipcRenderer.on('fs:directoryRemoved', unifiedHandler)
    ipcRenderer.on('fs:ready', unifiedHandler)
    ipcRenderer.on('fs:error', unifiedHandler)
    
    return () => {
      ipcRenderer.removeListener('fs:fileAdded', unifiedHandler)
      // ... other removeListener calls
    }
  }
}
```

### Frontend Service (src/services/electronFileSystemWatcher.ts)
```typescript
// Unified event processing with Redux dispatch
const fileSystemChangeCleanup = window.electronAPI!.fileSystem.onFileChange((data) => {
  if (!this.dispatch) return

  try {
    switch (data.type) {
      case 'add':
        if (data.node && data.parentPath) {
          console.log(`📄 File added: ${data.node.name}`)
          this.dispatch(addFileNode({ 
            parentPath: data.parentPath, 
            node: data.node 
          }))
          scheduleIndicatorCleanup(this.dispatch, data.node.path)
        }
        break
      // ... other cases
    }
  } catch (error) {
    console.error('❌ Error processing file system event:', error)
  }
})
```

### Redux State Management (src/store/fileSystemSlice.ts)
```typescript
// File tree updates with activity tracking
addFileNode: (state, action: PayloadAction<{ parentPath: string; node: FileNode }>) => {
  if (state.rootDirectory) {
    const { parentPath, node } = action.payload;
    const parentNode = findNodeByPath(state.rootDirectory, parentPath);
    if (parentNode && parentNode.children) {
      parentNode.children.push(node);
      sortFileNodes(parentNode.children);
      
      // Track activity with duplicate prevention
      addActivity(state, {
        id: `add-${Date.now()}-${Math.random().toString(36).substr(2, 9)}-${node.path}`,
        type: 'added',
        fileName: node.name,
        filePath: node.path,
        timestamp: new Date().toISOString()
      });
    }
  }
}
```

### Activity Duplicate Prevention
```typescript
function addActivity(state: FileSystemState, activity: FileActivity): void {
  // Check if activity with same ID already exists before adding
  if (state.recentActivity.some(a => a.id === activity.id)) return;
  
  state.recentActivity.unshift(activity); // Add to beginning
  state.lastActivityTime = activity.timestamp;
  
  // Keep only last 20 activities to prevent memory growth
  if (state.recentActivity.length > 20) {
    state.recentActivity = state.recentActivity.slice(0, 20);
  }
}
```

## Visual Indicator System

### Auto-Cleanup Service (src/services/visualIndicatorCleanup.ts)
```typescript
// 30-second auto-cleanup of visual indicators
let cleanupTimers: Map<string, NodeJS.Timeout> = new Map()

export const scheduleIndicatorCleanup = (dispatch: AppDispatch, filePath: string): void => {
  // Clear existing timer for this path
  if (cleanupTimers.has(filePath)) {
    clearTimeout(cleanupTimers.get(filePath)!)
    cleanupTimers.delete(filePath)
  }

  // Schedule cleanup after 30 seconds
  const timer = setTimeout(() => {
    dispatch(removeChangeIndicatorByPath(filePath))
    cleanupTimers.delete(filePath)
  }, 30000)

  cleanupTimers.set(filePath, timer)
}
```

### UI Components
- **FileTree**: Displays file hierarchy with change indicators
- **FileTreeNode**: Individual file/folder with visual state
- **ActivityFeed**: Real-time activity log with auto-scrolling

## Debugging Information

### Console Output Hierarchy
```
Main Process:
🔍 Scanning directory structure: [path]
✅ File system watcher ready and monitoring changes
📄 File added: [filename]
📝 File changed: [filename]
🗑️ File removed: [filename]

Frontend Expected (Currently Missing):
📄 File added: [filename]           // Service layer
🔧 Redux addFileNode called: {...}  // Redux action (debug mode)
🔧 Found parent node: [nodename]    // Redux state update (debug mode)
```

### Key Integration Points
1. **Chokidar → Main Process**: ✅ Working
2. **Main Process → IPC**: ✅ Working  
3. **IPC → Preload**: ✅ Working
4. **Preload → Frontend**: ❓ Unknown status
5. **Frontend → Redux**: ❓ Unknown status
6. **Redux → React**: ❓ Unknown status

### Debugging Commands
```typescript
// Add to Redux reducers for debugging:
console.log('🔧 Redux action called:', action.type, action.payload)

// Add to React components for debugging:
console.log('🎨 Component render:', props, state)

// Add to preload script for debugging:  
console.log('🌉 IPC event received:', eventType, data)
```

## Known Working Patterns

### Successful File Detection Chain:
1. User creates file in watched directory
2. Chokidar detects filesystem change
3. Main process gets file info and sends IPC event
4. Event includes proper data structure with node info
5. Console shows detection message

### Issues in State Chain:
1. Events reach frontend service (uncertain)
2. Redux actions dispatch (uncertain) 
3. React components re-render (not happening)
4. UI reflects changes (not happening)

## Recovery Notes

### What Worked:
- Simple, direct event handling without setTimeout delays
- Unified event listener instead of multiple separate ones
- Proper TypeScript interfaces and error handling
- Git restore for recovering from broken implementations

### What Broke Things:
- Complex race condition fixes with setTimeout
- Structural refactoring during debugging
- Multiple event listeners causing competition
- Overly complex duplicate prevention logic

**Recommendation**: Keep the current clean implementation and focus debugging on the Redux → React connection rather than the event detection system.