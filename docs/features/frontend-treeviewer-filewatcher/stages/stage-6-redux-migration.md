# Stage 6: Redux Migration

## Objective
Migrate state management from local React state to Redux Toolkit for better scalability and preparation for future features.

## Prerequisites
- Stage 5 completed (file selection working)
- File selection state currently managed in FileTree component
- Redux Toolkit already installed (@reduxjs/toolkit, react-redux)

## Implementation Steps

### 1. Create Redux Store Structure
Create `src/store/index.ts`:
```tsx
import { configureStore } from '@reduxjs/toolkit';
import fileSystemReducer from './fileSystemSlice';

export const store = configureStore({
  reducer: {
    fileSystem: fileSystemReducer,
  },
});

export type RootState = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
```

### 2. Create File System Slice
Create `src/store/fileSystemSlice.ts`:
```tsx
import { createSlice, type PayloadAction } from '@reduxjs/toolkit';
import { type FileNode } from '../types/fileSystem';

interface FileSystemState {
  selectedFileId: string | undefined;
  expandedFolders: Record<string, boolean>;
}

const initialState: FileSystemState = {
  selectedFileId: undefined,
  expandedFolders: {},
};

const fileSystemSlice = createSlice({
  name: 'fileSystem',
  initialState,
  reducers: {
    selectFile: (state, action: PayloadAction<string>) => {
      state.selectedFileId = action.payload;
    },
    clearSelection: (state) => {
      state.selectedFileId = undefined;
    },
    toggleFolder: (state, action: PayloadAction<string>) => {
      const folderId = action.payload;
      state.expandedFolders[folderId] = !state.expandedFolders[folderId];
    },
    setFolderExpanded: (state, action: PayloadAction<{ folderId: string; expanded: boolean }>) => {
      state.expandedFolders[action.payload.folderId] = action.payload.expanded;
    },
    resetFileSystem: (state) => {
      state.selectedFileId = undefined;
      state.expandedFolders = {};
    },
  },
});

export const { selectFile, clearSelection, toggleFolder, setFolderExpanded, resetFileSystem } = fileSystemSlice.actions;
export default fileSystemSlice.reducer;
```

### 3. Create Typed Hooks
Create `src/store/hooks.ts`:
```tsx
import { useDispatch, useSelector, type TypedUseSelectorHook } from 'react-redux';
import type { RootState, AppDispatch } from './index';

export const useAppDispatch = () => useDispatch<AppDispatch>();
export const useAppSelector: TypedUseSelectorHook<RootState> = useSelector;
```

### 4. Wrap App with Redux Provider
Update `src/main.tsx`:
```tsx
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { store } from './store/index.js';
import './index.css';
import App from './App.tsx';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Provider store={store}>
      <App />
    </Provider>
  </StrictMode>
);
```

### 5. Update FileTree Component
Migrate FileTree to use Redux:
```tsx
import { useAppSelector, useAppDispatch } from '../store/hooks';
import { selectFile } from '../store/fileSystemSlice';
import { type FileNode } from '../types/fileSystem';
import { FileTreeNode } from './FileTreeNode';

interface FileTreeProps {
  data: FileNode;
}

export function FileTree({ data }: FileTreeProps) {
  const dispatch = useAppDispatch();
  const selectedFileId = useAppSelector((state) => state.fileSystem.selectedFileId);

  const handleFileSelect = (node: FileNode) => {
    dispatch(selectFile(node.id));
    console.log('Selected file:', node.name, 'ID:', node.id);
  };

  return (
    <div className="text-sm">
      <FileTreeNode 
        node={data} 
        selectedFileId={selectedFileId}
        onFileSelect={handleFileSelect}
      />
    </div>
  );
}
```

### 6. Update FileTreeNode for Folder State
Migrate folder expand/collapse to Redux:
```tsx
import { useAppSelector, useAppDispatch } from '../store/hooks';
import { toggleFolder } from '../store/fileSystemSlice';

// In FileTreeNode component:
export function FileTreeNode({ 
  node, 
  depth = 0, 
  selectedFileId,
  onFileSelect 
}: FileTreeNodeProps) {
  const dispatch = useAppDispatch();
  const expandedFolders = useAppSelector((state) => state.fileSystem.expandedFolders);
  
  // Check if folder is expanded (default to true for initial state)
  const isExpanded = expandedFolders[node.id] !== undefined ? expandedFolders[node.id] : true;
  const indentWidth = depth * 8;
  const isSelected = selectedFileId === node.id;

  const handleClick = (e: React.MouseEvent) => {
    if (node.type === 'folder' && node.children && node.children.length > 0) {
      // Folder: toggle expand/collapse
      e.stopPropagation();
      dispatch(toggleFolder(node.id));
    } else if (node.type === 'file' && onFileSelect) {
      // File: select the file
      e.stopPropagation();
      onFileSelect(node);
    }
  };

  // Rest remains the same...
}
```

### 7. Initialize Expanded State
Add initialization for all folders to be expanded by default:
```tsx
// In fileSystemSlice.ts, add action:
initializeFolders: (state, action: PayloadAction<string[]>) => {
  action.payload.forEach(folderId => {
    if (state.expandedFolders[folderId] === undefined) {
      state.expandedFolders[folderId] = true; // Default expanded
    }
  });
},

// In FileTree component, collect all folder IDs and initialize:
useEffect(() => {
  const collectFolderIds = (node: FileNode): string[] => {
    const ids: string[] = [];
    if (node.type === 'folder') {
      ids.push(node.id);
      if (node.children) {
        node.children.forEach(child => {
          ids.push(...collectFolderIds(child));
        });
      }
    }
    return ids;
  };

  const folderIds = collectFolderIds(data);
  dispatch(initializeFolders(folderIds));
}, [data, dispatch]);
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] File selection still works (blue highlighting)
- [ ] Folder expand/collapse still works
- [ ] Redux DevTools shows state changes
- [ ] No console errors about missing providers
- [ ] State persists during component re-renders
- [ ] Multiple browser tabs share same state (if applicable)
- [ ] TypeScript compilation successful
- [ ] `npm run build` completes successfully

## Files Modified/Created
- `src/store/index.ts` - Redux store configuration
- `src/store/fileSystemSlice.ts` - File system state slice
- `src/store/hooks.ts` - Typed Redux hooks
- `src/main.tsx` - Add Redux Provider
- `src/components/FileTree.tsx` - Migrate to Redux
- `src/components/FileTreeNode.tsx` - Use Redux for folder state

## Expected Result
- **Same UI Behavior**: File tree looks and acts exactly the same
- **Redux State Management**: All state managed through Redux store
- **DevTools Integration**: Redux DevTools show state changes
- **Scalable Architecture**: Ready for complex state operations
- **Type Safety**: Full TypeScript support with typed hooks

## Key Features
- **Centralized State**: All file system state in Redux store
- **Action-Based Updates**: State changes through dispatched actions
- **Developer Tools**: Redux DevTools integration for debugging
- **Type Safety**: Fully typed Redux setup with TypeScript
- **Scalable**: Ready for complex features and state sharing

## Next Stage
[Stage 7: Code Viewer](./stage-7-code-viewer.md) - Add split view with code display panel

## Notes
- This stage maintains exact same UI/UX while migrating internals
- Prepares for future features requiring complex state management
- Redux DevTools provide excellent debugging capabilities
- State shape designed to accommodate future features (multi-selection, etc.)