# Stage 7: Code Viewer

## Objective
Add a code viewer panel that displays mock file contents when a file is selected in the tree, creating a VS Code-style split view.

## Prerequisites
- Stage 6 completed (Redux state management)
- File selection working with Redux
- Selected file ID stored in Redux state

## Implementation Steps

### 1. Create Mock File Contents
Create `src/data/mockFileContents.ts`:
```tsx
// Mock file contents for demonstration
export const mockFileContents: Record<string, string> = {
  // C# files
  'program-cs': `using System;

namespace KnowledgeNetwork
{
    class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("KnowledgeNetwork Code Analysis");
            var analyzer = new CodeAnalyzer();
            analyzer.Initialize();
        }
    }
}`,

  'codeanalyzer-cs': `using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace KnowledgeNetwork
{
    public class CodeAnalyzer
    {
        private readonly List<SyntaxTree> _syntaxTrees;
        
        public CodeAnalyzer()
        {
            _syntaxTrees = new List<SyntaxTree>();
        }
        
        public void Initialize()
        {
            // Initialize code analysis components
            Console.WriteLine("Code analyzer initialized");
        }
        
        public void AnalyzeProject(string projectPath)
        {
            // Analyze C# project files
            foreach (var file in Directory.GetFiles(projectPath, "*.cs"))
            {
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
                _syntaxTrees.Add(tree);
            }
        }
    }
}`,

  // TypeScript/React files
  'app-tsx': `import { BrowserRouter as Router, Routes, Route } from 'react-router-dom';
import { HomePage } from './pages/HomePage';
import { CodeAnalysisPage } from './pages/CodeAnalysisPage';

function App() {
  return (
    <Router>
      <div className="min-h-screen bg-gray-900 text-white">
        <Routes>
          <Route path="/" element={<HomePage />} />
          <Route path="/code-analysis" element={<CodeAnalysisPage />} />
        </Routes>
      </div>
    </Router>
  );
}

export default App;`,

  // Configuration files
  'package-json': `{
  "name": "frontend",
  "private": true,
  "version": "0.0.0",
  "type": "module",
  "scripts": {
    "dev": "vite",
    "build": "tsc -b && vite build",
    "lint": "eslint .",
    "preview": "vite preview"
  },
  "dependencies": {
    "@reduxjs/toolkit": "^2.8.2",
    "react": "^19.1.1",
    "react-dom": "^19.1.1",
    "react-redux": "^9.2.0"
  }
}`,

  // Default content for unknown files
  'default': `// File content not available
// This is a mock file viewer
// In a real application, this would load actual file content from the backend

console.log('Mock file content');`
};

// Helper function to get content by file ID
export function getFileContent(fileId: string): string {
  return mockFileContents[fileId] || mockFileContents['default'];
}

// Helper function to detect language for syntax highlighting
export function getFileLanguage(fileName: string): string {
  const extension = fileName.split('.').pop()?.toLowerCase();
  
  switch (extension) {
    case 'cs': return 'csharp';
    case 'tsx': case 'ts': return 'typescript';
    case 'jsx': case 'js': return 'javascript';
    case 'json': return 'json';
    case 'css': return 'css';
    case 'html': return 'html';
    case 'md': return 'markdown';
    default: return 'text';
  }
}`;

### 2. Create CodeViewer Component
Create `src/components/CodeViewer.tsx`:
```tsx
import { useAppSelector } from '../store/hooks';
import { getFileContent, getFileLanguage } from '../data/mockFileContents';
import { mockFileSystem } from '../data/mockFileSystem';
import { type FileNode } from '../types/fileSystem';

export function CodeViewer() {
  const selectedFileId = useAppSelector((state) => state.fileSystem.selectedFileId);

  // Find the selected file node
  const findFileById = (node: FileNode, id: string): FileNode | null => {
    if (node.id === id) return node;
    if (node.children) {
      for (const child of node.children) {
        const found = findFileById(child, id);
        if (found) return found;
      }
    }
    return null;
  };

  const selectedFile = selectedFileId ? findFileById(mockFileSystem, selectedFileId) : null;

  if (!selectedFile || selectedFile.type !== 'file') {
    return (
      <div className="flex-1 flex items-center justify-center bg-gray-850">
        <div className="text-center text-gray-400">
          <div className="text-6xl mb-4">📄</div>
          <h2 className="text-xl font-semibold mb-2">No File Selected</h2>
          <p>Select a file from the explorer to view its contents</p>
        </div>
      </div>
    );
  }

  const fileContent = getFileContent(selectedFile.id);
  const language = getFileLanguage(selectedFile.name);

  return (
    <div className="flex-1 flex flex-col bg-gray-850">
      {/* File Header */}
      <div className="flex items-center px-4 py-2 bg-gray-800 border-b border-gray-700">
        <div className="flex items-center gap-2">
          <span className="text-sm text-gray-300">{selectedFile.name}</span>
          <span className="text-xs text-gray-500 bg-gray-700 px-2 py-1 rounded">
            {language}
          </span>
        </div>
      </div>

      {/* Code Content */}
      <div className="flex-1 overflow-auto">
        <pre className="text-sm text-gray-300 p-4 font-mono leading-relaxed">
          <code>{fileContent}</code>
        </pre>
      </div>
    </div>
  );
}
```

### 3. Update Redux State for Code Viewer
Add code viewer state to `src/store/fileSystemSlice.ts`:
```tsx
interface FileSystemState {
  selectedFileId: string | undefined;
  expandedFolders: Record<string, boolean>;
  codeViewerVisible: boolean;
}

const initialState: FileSystemState = {
  selectedFileId: undefined,
  expandedFolders: {},
  codeViewerVisible: true, // Show code viewer by default
};

// Add actions:
toggleCodeViewer: (state) => {
  state.codeViewerVisible = !state.codeViewerVisible;
},
setCodeViewerVisible: (state, action: PayloadAction<boolean>) => {
  state.codeViewerVisible = action.payload;
},
```

### 4. Update AppLayout for Split View
Modify `src/components/AppLayout.tsx` to support code viewer:
```tsx
interface AppLayoutProps {
  sidebar: React.ReactNode;
  sidebarOpen: boolean;
  onToggleSidebar: () => void;
  codeViewer?: React.ReactNode;
  codeViewerVisible?: boolean;
  children: React.ReactNode;
}

export function AppLayout({ 
  sidebar, 
  sidebarOpen, 
  onToggleSidebar, 
  codeViewer,
  codeViewerVisible = false,
  children 
}: AppLayoutProps) {
  return (
    <div className="flex h-screen bg-gray-900">
      {/* Sidebar */}
      <div className={clsx(
        "bg-gray-800 border-r border-gray-700 transition-all duration-300",
        sidebarOpen ? "w-64" : "w-0 overflow-hidden"
      )}>
        {sidebar}
      </div>

      {/* Main Content Area */}
      <div className="flex-1 flex flex-col">
        {/* Header with toggle */}
        <header className="flex items-center justify-between p-4 bg-gray-800 border-b border-gray-700">
          <button
            onClick={onToggleSidebar}
            className="p-2 hover:bg-gray-700 rounded-md"
          >
            <Menu size={20} />
          </button>
          <h1 className="text-lg font-semibold">Knowledge Network</h1>
        </header>

        {/* Content with split view */}
        <div className="flex-1 flex">
          {/* Left content */}
          <div className={clsx(
            "transition-all duration-300",
            codeViewerVisible && codeViewer ? "flex-1" : "w-full"
          )}>
            {children}
          </div>

          {/* Code viewer (right panel) */}
          {codeViewerVisible && codeViewer && (
            <div className="w-1/2 border-l border-gray-700">
              {codeViewer}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
```

### 5. Update CodeAnalysisPage
Integrate code viewer into the page:
```tsx
import { useState } from 'react';
import { useAppSelector } from '../store/hooks';
import { AppLayout } from '../components/AppLayout';
import { Sidebar } from '../components/Sidebar';
import { FileTree } from '../components/FileTree';
import { CodeViewer } from '../components/CodeViewer';
import { mockFileSystem } from '../data/mockFileSystem';

export function CodeAnalysisPage() {
  const [sidebarOpen, setSidebarOpen] = useState(true);
  const codeViewerVisible = useAppSelector((state) => state.fileSystem.codeViewerVisible);
  const selectedFileId = useAppSelector((state) => state.fileSystem.selectedFileId);

  const sidebarContent = (
    <Sidebar title="File Explorer">
      <FileTree data={mockFileSystem} />
    </Sidebar>
  );

  const codeViewerContent = <CodeViewer />;

  return (
    <AppLayout
      sidebar={sidebarContent}
      sidebarOpen={sidebarOpen}
      onToggleSidebar={() => setSidebarOpen(!sidebarOpen)}
      codeViewer={codeViewerContent}
      codeViewerVisible={codeViewerVisible && !!selectedFileId}
    >
      <div className="p-8">
        <h1 className="text-3xl font-bold text-blue-400 mb-4">Code Analysis</h1>
        <p className="text-gray-400 text-lg mb-8">
          Select a file from the explorer to view and analyze its content
        </p>
        
        {!selectedFileId ? (
          <div className="bg-gray-800 rounded-lg p-6 border border-gray-700">
            <h2 className="text-xl font-semibold mb-4">Welcome to Code Analysis</h2>
            <p className="text-gray-300 mb-4">
              Click on any file in the explorer to:
            </p>
            <ul className="space-y-2 text-gray-300">
              <li>• View file content</li>
              <li>• See C# analysis results</li>
              <li>• Explore control flow graphs</li>
              <li>• Interactive code analysis</li>
            </ul>
          </div>
        ) : (
          <div className="bg-gray-800 rounded-lg p-6 border border-gray-700">
            <h2 className="text-xl font-semibold mb-4">Analysis Dashboard</h2>
            <p className="text-gray-300 mb-4">
              File content is displayed in the code viewer panel →
            </p>
            <div className="grid grid-cols-2 gap-4">
              <div className="bg-gray-700 rounded-lg p-4">
                <h3 className="font-semibold mb-2">Code Metrics</h3>
                <p className="text-sm text-gray-400">Lines, complexity, etc.</p>
              </div>
              <div className="bg-gray-700 rounded-lg p-4">
                <h3 className="font-semibold mb-2">Analysis Results</h3>
                <p className="text-sm text-gray-400">Issues, suggestions, etc.</p>
              </div>
            </div>
          </div>
        )}
      </div>
    </AppLayout>
  );
}
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] File selection works (blue highlighting)
- [ ] Code viewer appears when file is selected
- [ ] Code viewer shows mock content for different file types
- [ ] File header shows file name and language
- [ ] Split view layout works properly
- [ ] No file selected shows appropriate empty state
- [ ] TypeScript compilation successful
- [ ] `npm run build` completes successfully

## Files Created/Modified
- `src/data/mockFileContents.ts` - Mock file content data
- `src/components/CodeViewer.tsx` - New code viewer component
- `src/store/fileSystemSlice.ts` - Add code viewer visibility state
- `src/components/AppLayout.tsx` - Support split view with code viewer
- `src/pages/CodeAnalysisPage.tsx` - Integrate code viewer

## Expected Result
- **Split View Layout**: File tree on left, code viewer on right
- **File Content Display**: Mock content shown when file selected
- **Language Detection**: File language detected and displayed
- **Empty State**: Helpful message when no file selected
- **Responsive Design**: Layout adapts to different screen sizes

## Key Features
- **VS Code-Style Split View**: Professional layout with sidebar and code panel
- **Mock Content System**: Realistic file contents for different languages
- **Language Detection**: Automatic language detection from file extensions
- **Redux Integration**: Code viewer visibility managed in Redux
- **File Header**: Shows file name and detected language

## Next Stage
[Stage 8: UX Enhancements](./stage-8-ux-enhancements.md) - Add search, keyboard navigation, and polish

## Notes
- Code viewer uses mock content initially (real files integration later)
- Language detection prepares for future syntax highlighting
- Split view layout matches VS Code user expectations
- Redux state ready for code viewer toggle functionality