# Architecture Decisions

## Core Principles
1. **Always Runnable** - Each stage results in working application
2. **Frontend First** - No backend dependency initially
3. **Mock Data Driven** - Realistic data without real files
4. **Progressive Enhancement** - Features added incrementally

## Technology Choices

### State Management: Redux Toolkit
**Why:** 
- Complex nested state (file tree)
- Multiple components need access
- Time-travel debugging
- Better than Context for this scale

**Structure:**
- `fileSystemSlice` - File tree, expanded folders, selection
- `editorSlice` - Open files, active file, tabs

### Styling: Tailwind CSS + clsx
**Why:**
- Consistent with existing codebase
- clsx for conditional classes
- Dark theme support built-in
- Utility-first approach

### Icons: Lucide React
**Why:**
- Tree-shakeable
- Consistent design
- Includes all file/folder icons needed
- TypeScript support

### Routing: React Router DOM
**Why:**
- Separate page for code analysis
- History management
- Nested routes possible

### File Watching: Chokidar (Future)
**Why:**
- Runs in Node.js (frontend process)
- More efficient than C# watching
- Better integration with Vite
- Event-driven updates

## Component Architecture

### Hierarchical Structure
```
AppLayout
├── Sidebar
│   └── FileTree
│       └── FileTreeNode (recursive)
└── MainContent
    ├── CodeViewer
    └── AnalysisPanel
```

### Component Responsibilities
- **FileTree**: Container component, handles data fetching
- **FileTreeNode**: Recursive component for tree rendering
- **AppLayout**: Layout wrapper with sidebar toggle
- **Sidebar**: Collapsible container with resize handle

### State Architecture
```typescript
// Redux Store Structure
{
  fileSystem: {
    files: Map<string, FileNode>,
    expanded: Set<string>,
    selected: string | null,
    searchQuery: string,
    loading: boolean
  },
  editor: {
    openFiles: string[],
    activeFile: string | null,
    fileContents: Map<string, string>
  }
}
```

## Data Flow

### File Selection Flow
1. User clicks file in tree
2. Dispatch `selectFile(path)` action
3. `fileSystemSlice` updates selected state
4. Components re-render with new selection
5. Code viewer loads file content

### Tree Expansion Flow
1. User clicks folder
2. Dispatch `toggleExpanded(path)` action
3. `fileSystemSlice` updates expanded set
4. Tree re-renders showing/hiding children

## Performance Considerations

### Initial Implementation
- Static mock data (< 1000 nodes)
- Simple tree rendering
- No virtualization needed

### Future Optimizations
- Virtual scrolling for large trees
- Lazy loading of folder contents
- Debounced search
- Memoized components

## Mock Data Strategy

### Development Phases
1. **Static JSON** - Hardcoded tree structure
2. **Dynamic Mock** - Programmatically generated
3. **File System API** - Node.js file reading
4. **Chokidar Integration** - Real-time updates

### Mock Data Structure
```typescript
interface FileNode {
  id: string;
  name: string;
  type: 'file' | 'folder';
  path: string;
  children?: FileNode[];
  extension?: string;
  size?: number;
  modified?: Date;
}
```

## Integration Points

### Current (Frontend Only)
- Mock file system data
- No real file reading
- No backend communication

### Phase 2 (File System)
- Node.js file reading APIs
- Chokidar file watching
- Real directory scanning

### Phase 3 (Backend Integration)
- C# code analysis API
- File content analysis
- CFG visualization

## Design Patterns

### Container/Presenter Pattern
- Container components manage state
- Presenter components handle UI
- Clear separation of concerns

### Recursive Components
- FileTreeNode renders itself and children
- Handles arbitrary tree depth
- Consistent styling at all levels

### Event-Driven Updates
- Redux actions for all state changes
- Components react to state changes
- No direct component communication