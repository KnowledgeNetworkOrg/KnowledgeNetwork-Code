# Stage 8: UX Enhancements

## Objective
Add search functionality and keyboard navigation to complete the VS Code-style file tree experience with professional polish.

## Prerequisites
- Stage 7 completed (code viewer with split view)
- Redux state management in place
- File selection and code viewer working

## Implementation Steps

### 1. Add Search State to Redux
Update `src/store/fileSystemSlice.ts`:
```tsx
interface FileSystemState {
  selectedFileId: string | undefined;
  expandedFolders: Record<string, boolean>;
  codeViewerVisible: boolean;
  searchQuery: string;
  searchResults: string[]; // File IDs that match search
}

const initialState: FileSystemState = {
  selectedFileId: undefined,
  expandedFolders: {},
  codeViewerVisible: true,
  searchQuery: '',
  searchResults: [],
};

// Add actions:
setSearchQuery: (state, action: PayloadAction<string>) => {
  state.searchQuery = action.payload;
},
setSearchResults: (state, action: PayloadAction<string[]>) => {
  state.searchResults = action.payload;
},
clearSearch: (state) => {
  state.searchQuery = '';
  state.searchResults = [];
},
```

### 2. Create SearchBox Component
Create `src/components/SearchBox.tsx`:
```tsx
import { useState, useEffect } from 'react';
import { Search, X } from 'lucide-react';
import { useAppSelector, useAppDispatch } from '../store/hooks';
import { setSearchQuery, setSearchResults, clearSearch } from '../store/fileSystemSlice';
import { mockFileSystem } from '../data/mockFileSystem';
import { type FileNode } from '../types/fileSystem';

export function SearchBox() {
  const dispatch = useAppDispatch();
  const searchQuery = useAppSelector((state) => state.fileSystem.searchQuery);
  const [localQuery, setLocalQuery] = useState(searchQuery);

  // Search function
  const searchFiles = (query: string, node: FileNode, results: string[] = []): string[] => {
    if (node.name.toLowerCase().includes(query.toLowerCase())) {
      results.push(node.id);
    }
    
    if (node.children) {
      node.children.forEach(child => {
        searchFiles(query, child, results);
      });
    }
    
    return results;
  };

  // Update search results when query changes
  useEffect(() => {
    if (localQuery.trim()) {
      const results = searchFiles(localQuery.trim(), mockFileSystem);
      dispatch(setSearchResults(results));
      dispatch(setSearchQuery(localQuery));
    } else {
      dispatch(clearSearch());
    }
  }, [localQuery, dispatch]);

  const handleClear = () => {
    setLocalQuery('');
    dispatch(clearSearch());
  };

  return (
    <div className="px-3 py-2 border-b border-gray-700">
      <div className="relative">
        <Search 
          size={16} 
          className="absolute left-3 top-1/2 transform -translate-y-1/2 text-gray-400" 
        />
        <input
          type="text"
          placeholder="Search files..."
          value={localQuery}
          onChange={(e) => setLocalQuery(e.target.value)}
          className="w-full pl-10 pr-8 py-2 bg-gray-700 border border-gray-600 rounded-md text-sm text-gray-300 placeholder-gray-500 focus:outline-none focus:border-blue-500 focus:bg-gray-650"
        />
        {localQuery && (
          <button
            onClick={handleClear}
            className="absolute right-3 top-1/2 transform -translate-y-1/2 text-gray-400 hover:text-gray-300"
          >
            <X size={16} />
          </button>
        )}
      </div>
    </div>
  );
}
```

### 3. Update FileTreeNode for Search Highlighting
Update `src/components/FileTreeNode.tsx`:
```tsx
export function FileTreeNode({ 
  node, 
  depth = 0, 
  selectedFileId,
  onFileSelect 
}: FileTreeNodeProps) {
  const dispatch = useAppDispatch();
  const expandedFolders = useAppSelector((state) => state.fileSystem.expandedFolders);
  const searchQuery = useAppSelector((state) => state.fileSystem.searchQuery);
  const searchResults = useAppSelector((state) => state.fileSystem.searchResults);
  
  const isExpanded = expandedFolders[node.id] !== undefined ? expandedFolders[node.id] : true;
  const indentWidth = depth * 8;
  const isSelected = selectedFileId === node.id;
  const isSearchMatch = searchResults.includes(node.id);
  const hasSearchQuery = searchQuery.trim().length > 0;

  // Hide nodes that don't match search (and their parents don't contain matches)
  const shouldShow = !hasSearchQuery || isSearchMatch || (node.children && hasChildMatches(node));

  if (!shouldShow) return null;

  // ... existing code ...

  // Update className for search highlighting
  <div 
    className={clsx(
      "flex items-center gap-2 px-2 py-1 cursor-pointer text-sm min-w-0 transition-colors",
      {
        "bg-blue-600/30 hover:bg-blue-600/40": isSelected && node.type === 'file',
        "bg-yellow-600/20 hover:bg-yellow-600/30": !isSelected && isSearchMatch && hasSearchQuery,
        "hover:bg-gray-700": !isSelected && (!isSearchMatch || !hasSearchQuery) && node.type === 'folder'
      }
    )}
    style={{ paddingLeft: `${8 + indentWidth}px` }}
    onClick={handleClick}
  >

  // Highlight search text in file names
  const highlightSearchText = (text: string, query: string) => {
    if (!query.trim()) return text;
    
    const parts = text.split(new RegExp(`(${query})`, 'gi'));
    return parts.map((part, i) => 
      part.toLowerCase() === query.toLowerCase() ? (
        <mark key={i} className="bg-yellow-400 text-black px-1">{part}</mark>
      ) : (
        part
      )
    );
  };

  <span 
    className={clsx(
      "truncate flex-1 min-w-0 transition-colors",
      {
        "text-gray-300": !isSelected && (!isSearchMatch || !hasSearchQuery),
        "text-white font-medium": isSelected && node.type === 'file',
        "text-yellow-200 font-medium": !isSelected && isSearchMatch && hasSearchQuery
      }
    )}
    title={node.name}
  >
    {hasSearchQuery ? highlightSearchText(node.name, searchQuery) : node.name}
  </span>
}

// Helper function to check if node has child matches
function hasChildMatches(node: FileNode): boolean {
  if (!node.children) return false;
  
  return node.children.some(child => 
    searchResults.includes(child.id) || hasChildMatches(child)
  );
}
```

### 4. Add Keyboard Navigation
Update `src/components/FileTree.tsx`:
```tsx
import { useEffect, useRef } from 'react';
import { useAppSelector, useAppDispatch } from '../store/hooks';
import { selectFile, initializeFolders, toggleFolder } from '../store/fileSystemSlice';
import { type FileNode } from '../types/fileSystem';
import { FileTreeNode } from './FileTreeNode';
import { SearchBox } from './SearchBox';

export function FileTree({ data }: FileTreeProps) {
  const dispatch = useAppDispatch();
  const selectedFileId = useAppSelector((state) => state.fileSystem.selectedFileId);
  const searchResults = useAppSelector((state) => state.fileSystem.searchResults);
  const treeRef = useRef<HTMLDivElement>(null);

  // ... existing useEffect for folder initialization ...

  // Keyboard navigation
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.target instanceof HTMLInputElement) return; // Don't interfere with search input
      
      const allFiles = getAllFiles(data);
      const currentIndex = selectedFileId ? allFiles.findIndex(f => f.id === selectedFileId) : -1;
      
      switch (e.key) {
        case 'ArrowDown':
          e.preventDefault();
          if (currentIndex < allFiles.length - 1) {
            const nextFile = allFiles[currentIndex + 1];
            if (nextFile.type === 'file') {
              dispatch(selectFile(nextFile.id));
            }
          }
          break;
          
        case 'ArrowUp':
          e.preventDefault();
          if (currentIndex > 0) {
            const prevFile = allFiles[currentIndex - 1];
            if (prevFile.type === 'file') {
              dispatch(selectFile(prevFile.id));
            }
          }
          break;
          
        case 'Enter':
          if (selectedFileId) {
            const selectedFile = allFiles.find(f => f.id === selectedFileId);
            if (selectedFile?.type === 'folder') {
              dispatch(toggleFolder(selectedFile.id));
            }
          }
          break;
          
        case 'Escape':
          // Clear selection or search
          if (searchResults.length > 0) {
            dispatch(clearSearch());
          }
          break;
      }
    };

    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [selectedFileId, searchResults, dispatch, data]);

  // Helper to get all files in tree order
  const getAllFiles = (node: FileNode, files: FileNode[] = []): FileNode[] => {
    files.push(node);
    if (node.children) {
      node.children.forEach(child => getAllFiles(child, files));
    }
    return files;
  };

  return (
    <div ref={treeRef} className="text-sm">
      <SearchBox />
      <div className="max-h-full overflow-auto">
        <FileTreeNode 
          node={data} 
          selectedFileId={selectedFileId}
          onFileSelect={handleFileSelect}
        />
      </div>
    </div>
  );
}
```

### 5. Add Search Results Counter
Update `src/components/SearchBox.tsx` to show results count:
```tsx
export function SearchBox() {
  // ... existing code ...
  
  const searchResults = useAppSelector((state) => state.fileSystem.searchResults);
  const hasResults = searchResults.length > 0;
  const hasQuery = searchQuery.trim().length > 0;

  return (
    <div className="px-3 py-2 border-b border-gray-700">
      <div className="relative">
        {/* ... existing search input ... */}
      </div>
      
      {/* Results counter */}
      {hasQuery && (
        <div className="mt-2 text-xs text-gray-400">
          {hasResults ? (
            `${searchResults.length} result${searchResults.length === 1 ? '' : 's'} found`
          ) : (
            'No results found'
          )}
        </div>
      )}
    </div>
  );
}
```

### 6. Add Keyboard Shortcuts Help
Create `src/components/KeyboardShortcuts.tsx`:
```tsx
import { useState } from 'react';
import { HelpCircle, Keyboard } from 'lucide-react';

export function KeyboardShortcuts() {
  const [showHelp, setShowHelp] = useState(false);

  if (!showHelp) {
    return (
      <button
        onClick={() => setShowHelp(true)}
        className="p-2 text-gray-400 hover:text-gray-300 transition-colors"
        title="Keyboard shortcuts"
      >
        <Keyboard size={16} />
      </button>
    );
  }

  return (
    <div className="absolute bottom-4 right-4 bg-gray-800 border border-gray-700 rounded-lg p-4 shadow-lg z-50">
      <div className="flex items-center justify-between mb-3">
        <h3 className="text-sm font-semibold text-white">Keyboard Shortcuts</h3>
        <button
          onClick={() => setShowHelp(false)}
          className="text-gray-400 hover:text-gray-300"
        >
          ×
        </button>
      </div>
      
      <div className="space-y-2 text-xs">
        <div className="flex justify-between">
          <span className="text-gray-400">↑/↓</span>
          <span className="text-gray-300">Navigate files</span>
        </div>
        <div className="flex justify-between">
          <span className="text-gray-400">Enter</span>
          <span className="text-gray-300">Toggle folder</span>
        </div>
        <div className="flex justify-between">
          <span className="text-gray-400">Esc</span>
          <span className="text-gray-300">Clear search</span>
        </div>
        <div className="flex justify-between">
          <span className="text-gray-400">Ctrl+F</span>
          <span className="text-gray-300">Focus search</span>
        </div>
      </div>
    </div>
  );
}
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] Search box appears at top of file explorer
- [ ] Typing in search filters files and highlights matches
- [ ] Search results counter shows correct count
- [ ] Matched files are highlighted with yellow background
- [ ] Search text is highlighted within file names
- [ ] Clear search (X button) works properly
- [ ] Keyboard navigation: ↑/↓ arrows select files
- [ ] Enter key toggles folders when folder selected
- [ ] Escape key clears search
- [ ] TypeScript compilation successful
- [ ] `npm run build` completes successfully

## Files Created/Modified
- `src/store/fileSystemSlice.ts` - Add search state and actions
- `src/components/SearchBox.tsx` - New search component
- `src/components/FileTreeNode.tsx` - Add search highlighting and filtering
- `src/components/FileTree.tsx` - Add keyboard navigation and search integration
- `src/components/KeyboardShortcuts.tsx` - Optional keyboard shortcuts help

## Expected Result
- **Search Functionality**: Real-time file search with highlighting
- **Keyboard Navigation**: Arrow keys, Enter, Escape shortcuts
- **Visual Feedback**: Search matches highlighted, results counter
- **Professional Polish**: VS Code-level UX with smooth interactions

## Key Features
- **Real-time Search**: Instant filtering as user types
- **Search Highlighting**: Matched files and text highlighted
- **Keyboard Navigation**: Full keyboard control like VS Code
- **Results Counter**: Shows number of search matches
- **Search Clearing**: Easy to clear search and return to full view

## Next Steps
This completes the VS Code-style file tree viewer! Future enhancements could include:
- Syntax highlighting in code viewer
- File context menus
- Drag and drop file operations
- Integration with real file system via backend
- Git status indicators
- File watching for real-time updates

## Notes
- Search is case-insensitive and matches partial file names
- Keyboard navigation focuses on file selection for code viewing
- Search state persists in Redux for potential cross-component usage
- Foundation established for advanced features like multi-file search