# Stage 3: Static Tree Display

## Objective
Replace placeholder content with real file tree components using mock data.

## Prerequisites
- Stage 2 completed (layout working)
- Sidebar structure in place
- No console errors

## Implementation Steps

### 1. Create TypeScript Interfaces
Create `src/types/fileSystem.ts`:
```typescript
export interface FileNode {
  id: string;
  name: string;
  type: 'file' | 'folder';
  path: string;
  children?: FileNode[];
  extension?: string;
  size?: number;
  modified?: string;
}
```

### 2. Create FileIcon Component
Create `src/components/FileIcon.tsx`:
```tsx
import { 
  Folder, 
  File, 
  FileText, 
  Settings, 
  Code2, 
  FileJson, 
  Package, 
  FileType 
} from 'lucide-react';

interface FileIconProps {
  type: 'file' | 'folder';
  extension?: string;
  isOpen?: boolean;
  size?: number;
}

export function FileIcon({ type, extension, isOpen = false, size = 16 }: FileIconProps) {
  if (type === 'folder') {
    return <Folder size={size} className="text-blue-400" />;
  }

  // File icons based on extension
  switch (extension?.toLowerCase()) {
    case 'ts':
    case 'tsx':
      return <FileType size={size} className="text-blue-500" />;
    case 'js':
    case 'jsx':
      return <FileType size={size} className="text-yellow-500" />;
    case 'cs':
      return <Code2 size={size} className="text-purple-500" />;
    case 'json':
      return <FileJson size={size} className="text-yellow-600" />;
    case 'md':
      return <FileText size={size} className="text-gray-400" />;
    case 'txt':
      return <FileText size={size} className="text-gray-500" />;
    default:
      return <File size={size} className="text-gray-400" />;
  }
}
```

### 3. Create FileTreeNode Component
Create `src/components/FileTreeNode.tsx`:
```tsx
import { type FileNode } from '../types/fileSystem';
import { FileIcon } from './FileIcon';

interface FileTreeNodeProps {
  node: FileNode;
  depth?: number;
}

export function FileTreeNode({ node, depth = 0 }: FileTreeNodeProps) {
  const indentWidth = depth * 20; // 20px per level

  return (
    <div>
      {/* Current Node */}
      <div 
        className="flex items-center gap-2 px-2 py-1 hover:bg-gray-700 cursor-pointer text-sm"
        style={{ paddingLeft: `${8 + indentWidth}px` }}
      >
        <FileIcon 
          type={node.type} 
          extension={node.extension}
          size={16}
        />
        <span className="text-gray-300 truncate">{node.name}</span>
      </div>

      {/* Children (always shown for now) */}
      {node.children && node.children.map(child => (
        <FileTreeNode 
          key={child.id} 
          node={child} 
          depth={depth + 1}
        />
      ))}
    </div>
  );
}
```

### 4. Create FileTree Component
Create `src/components/FileTree.tsx`:
```tsx
import { type FileNode } from '../types/fileSystem';
import { FileTreeNode } from './FileTreeNode';

interface FileTreeProps {
  data: FileNode;
}

export function FileTree({ data }: FileTreeProps) {
  return (
    <div className="text-sm">
      <FileTreeNode node={data} />
    </div>
  );
}
```

### 5. Create Mock Data
Create `src/data/mockFileSystem.ts`:
```typescript
import { type FileNode } from '../types/fileSystem';

export const mockFileSystem: FileNode = {
  id: 'root',
  name: 'KnowledgeNetwork1',
  type: 'folder',
  path: '/',
  children: [
    {
      id: 'src',
      name: 'src',
      type: 'folder',
      path: '/src',
      children: [
        {
          id: 'backend',
          name: 'backend',
          type: 'folder',
          path: '/src/backend',
          children: [
            {
              id: 'controllers',
              name: 'Controllers',
              type: 'folder',
              path: '/src/backend/Controllers',
              children: [
                {
                  id: 'code-analysis-controller',
                  name: 'CodeAnalysisController.cs',
                  type: 'file',
                  path: '/src/backend/Controllers/CodeAnalysisController.cs',
                  extension: 'cs',
                  size: 4523,
                  modified: '2024-01-15T10:30:00'
                },
                {
                  id: 'graph-controller',
                  name: 'GraphController.cs',
                  type: 'file',
                  path: '/src/backend/Controllers/GraphController.cs',
                  extension: 'cs',
                  size: 2156,
                  modified: '2024-01-15T09:45:00'
                }
              ]
            },
            {
              id: 'services',
              name: 'Services',
              type: 'folder',
              path: '/src/backend/Services',
              children: [
                {
                  id: 'csharp-analysis-service',
                  name: 'CSharpAnalysisService.cs',
                  type: 'file',
                  path: '/src/backend/Services/CSharpAnalysisService.cs',
                  extension: 'cs',
                  size: 8934,
                  modified: '2024-01-15T11:20:00'
                }
              ]
            }
          ]
        },
        {
          id: 'frontend',
          name: 'frontend',
          type: 'folder',
          path: '/src/frontend',
          children: [
            {
              id: 'src-frontend',
              name: 'src',
              type: 'folder',
              path: '/src/frontend/src',
              children: [
                {
                  id: 'app-tsx',
                  name: 'App.tsx',
                  type: 'file',
                  path: '/src/frontend/src/App.tsx',
                  extension: 'tsx',
                  size: 2156,
                  modified: '2024-01-15T14:20:00'
                },
                {
                  id: 'components',
                  name: 'components',
                  type: 'folder',
                  path: '/src/frontend/src/components',
                  children: [
                    {
                      id: 'app-layout',
                      name: 'AppLayout.tsx',
                      type: 'file',
                      path: '/src/frontend/src/components/AppLayout.tsx',
                      extension: 'tsx',
                      size: 1543,
                      modified: '2024-01-15T15:30:00'
                    }
                  ]
                }
              ]
            },
            {
              id: 'package-json',
              name: 'package.json',
              type: 'file',
              path: '/src/frontend/package.json',
              extension: 'json',
              size: 1543,
              modified: '2024-01-15T12:00:00'
            }
          ]
        }
      ]
    },
    {
      id: 'docs',
      name: 'docs',
      type: 'folder',
      path: '/docs',
      children: [
        {
          id: 'readme',
          name: 'README.md',
          type: 'file',
          path: '/docs/README.md',
          extension: 'md',
          size: 1234,
          modified: '2024-01-15T08:00:00'
        }
      ]
    }
  ]
};
```

### 6. Update CodeAnalysisPage
Update `src/pages/CodeAnalysisPage.tsx`:
```tsx
import { useState } from 'react';
import { AppLayout } from '../components/AppLayout';
import { Sidebar } from '../components/Sidebar';
import { FileTree } from '../components/FileTree';
import { mockFileSystem } from '../data/mockFileSystem';

export function CodeAnalysisPage() {
  const [sidebarOpen, setSidebarOpen] = useState(true);

  const sidebarContent = (
    <Sidebar title="File Explorer">
      <FileTree data={mockFileSystem} />
    </Sidebar>
  );

  return (
    <AppLayout
      sidebar={sidebarContent}
      sidebarOpen={sidebarOpen}
      onToggleSidebar={() => setSidebarOpen(!sidebarOpen)}
    >
      <div className="p-8">
        <h1 className="text-3xl font-bold text-blue-400 mb-4">Code Analysis</h1>
        <p className="text-gray-400 text-lg mb-8">
          Select a file from the explorer to view and analyze its content
        </p>
        
        <div className="bg-gray-800 rounded-lg p-6 border border-gray-700">
          <h2 className="text-xl font-semibold mb-4">Main Content Area</h2>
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
      </div>
    </AppLayout>
  );
}
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] See file tree with proper icons
- [ ] Folder icons are blue
- [ ] File icons have different colors by extension (.cs, .tsx, .json, .md)
- [ ] Tree shows proper indentation (20px per level)
- [ ] All file and folder names are visible
- [ ] Tree is scrollable if needed
- [ ] No console errors
- [ ] Hover effects work on tree items

## Files Created
- `src/types/fileSystem.ts` - TypeScript interfaces
- `src/components/FileIcon.tsx` - Icon resolver component
- `src/components/FileTreeNode.tsx` - Individual tree node
- `src/components/FileTree.tsx` - Tree container
- `src/data/mockFileSystem.ts` - Mock data structure

## Files Modified
- `src/pages/CodeAnalysisPage.tsx` - Use FileTree component

## Expected Result
- Professional file tree with proper icons
- Color-coded files by extension
- Proper hierarchical indentation
- Hover effects on tree items
- Realistic project structure
- All files and folders always visible (no expand/collapse yet)

## Next Stage
[Stage 4: Folder Interactions](./stage-4-folder-interactions.md) - Add expand/collapse functionality