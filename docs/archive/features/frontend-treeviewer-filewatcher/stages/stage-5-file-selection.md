# Stage 5: File Selection

## Objective
Add file selection functionality with visual highlighting, similar to VS Code's file selection behavior.

## Prerequisites
- Stage 4 completed (expand/collapse interactions)
- Interactive folder navigation working
- Chevron icons and state management in place

## Implementation Steps

### 1. Add Selection State Management
Update `src/components/FileTreeNode.tsx` to track selected state:
```tsx
import { useState } from 'react';
import { ChevronRight, ChevronDown } from 'lucide-react';
import { type FileNode } from '../types/fileSystem';
import { FileIcon } from './FileIcon';

interface FileTreeNodeProps {
  node: FileNode;
  depth?: number;
  selectedFileId?: string;
  onFileSelect?: (node: FileNode) => void;
}

export function FileTreeNode({ 
  node, 
  depth = 0, 
  selectedFileId,
  onFileSelect 
}: FileTreeNodeProps) {
  const [isExpanded, setIsExpanded] = useState(true);
  const indentWidth = depth * 8;
  const isSelected = selectedFileId === node.id;

  const handleToggle = (e: React.MouseEvent) => {
    if (node.type === 'folder' && node.children && node.children.length > 0) {
      e.stopPropagation();
      setIsExpanded(!isExpanded);
    }
  };

  const handleFileSelect = (e: React.MouseEvent) => {
    if (node.type === 'file' && onFileSelect) {
      e.stopPropagation();
      onFileSelect(node);
    }
  };

  // Rest of component...
}
```

### 2. Add Visual Selection Highlighting
Apply conditional styling for selected files:
```tsx
{/* Current Node */}
<div 
  className={clsx(
    "flex items-center gap-2 px-2 py-1 cursor-pointer text-sm min-w-0",
    "hover:bg-gray-700 transition-colors",
    {
      // Selected file gets blue background (VS Code style)
      "bg-blue-600/30 hover:bg-blue-600/40": isSelected && node.type === 'file',
      // Folders get hover but no selection background
      "hover:bg-gray-700": !isSelected || node.type === 'folder'
    }
  )}
  style={{ paddingLeft: `${8 + indentWidth}px` }}
  onClick={node.type === 'folder' ? handleToggle : handleFileSelect}
>
```

### 3. Propagate Selection State
Pass selection props down through the tree:
```tsx
{/* Children (only if expanded) */}
{node.children && isExpanded && node.children.map(child => (
  <FileTreeNode 
    key={child.id} 
    node={child} 
    depth={depth + 1}
    selectedFileId={selectedFileId}
    onFileSelect={onFileSelect}
  />
))}
```

### 4. Update Parent Components
Update `src/components/FileTree.tsx` to manage global selection state:
```tsx
import { useState } from 'react';
import { FileTreeNode } from './FileTreeNode';
import { type FileNode } from '../types/fileSystem';
import { mockFileSystem } from '../data/mockFileSystem';

export function FileTree() {
  const [selectedFileId, setSelectedFileId] = useState<string | undefined>();

  const handleFileSelect = (node: FileNode) => {
    setSelectedFileId(node.id);
    console.log('Selected file:', node.name, 'ID:', node.id);
  };

  return (
    <div className="text-sm">
      <FileTreeNode 
        node={mockFileSystem} 
        selectedFileId={selectedFileId}
        onFileSelect={handleFileSelect}
      />
    </div>
  );
}
```

### 5. Add Selection Visual Feedback
Enhance the selected state with proper contrast and accessibility:
```tsx
<span 
  className={clsx(
    "truncate flex-1 min-w-0 transition-colors",
    {
      "text-gray-300": !isSelected,
      "text-white font-medium": isSelected && node.type === 'file'
    }
  )}
  title={node.name}
>
  {node.name}
</span>
```

### 6. Handle Folder vs File Interaction
Ensure folders toggle on click, files select on click:
```tsx
const handleClick = (e: React.MouseEvent) => {
  if (node.type === 'folder' && node.children && node.children.length > 0) {
    // Folder: toggle expand/collapse
    e.stopPropagation();
    setIsExpanded(!isExpanded);
  } else if (node.type === 'file' && onFileSelect) {
    // File: select the file
    e.stopPropagation();
    onFileSelect(node);
  }
};
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] Click on files to select them
- [ ] Selected file shows blue highlight background
- [ ] Selected file text becomes white and slightly bold
- [ ] Only one file can be selected at a time
- [ ] Clicking another file deselects the previous one
- [ ] Folders still expand/collapse on click (no selection)
- [ ] Console shows "Selected file: X ID: Y" when clicking files
- [ ] Hover effects still work for both files and folders
- [ ] No console errors or warnings

## Files Modified
- `src/components/FileTreeNode.tsx` - Add selection state and handlers
- `src/components/FileTree.tsx` - Manage global selection state

## Expected Result
- **File Selection**: Click files to select with visual feedback
- **Blue Highlighting**: Selected files show VS Code-style blue background
- **Single Selection**: Only one file selected at a time
- **Folder Behavior**: Folders expand/collapse, don't get selected
- **Visual Feedback**: Selected files have white text and blue background
- **Proper Interaction**: Clear distinction between file and folder clicks

## Key Features
- **Visual Selection**: Blue background for selected files (VS Code-style)
- **Single Selection Mode**: One file selected at a time
- **File vs Folder Logic**: Files select, folders expand/collapse
- **Proper State Management**: Selection state managed at tree level
- **Console Feedback**: Selected file info logged to console
- **Accessibility**: High contrast for selected files

## Next Stage
[Stage 6: Redux Migration](./stage-6-redux-migration.md) - Move state management to Redux Toolkit

## Notes
- Selection only applies to files, not folders
- Uses VS Code's blue selection color (blue-600/30 background)
- Prepares for future multi-selection and code viewer integration
- State management kept simple before Redux migration in Stage 6