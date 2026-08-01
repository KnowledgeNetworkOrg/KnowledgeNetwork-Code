# Stage 4: Folder Interactions

## Objective
Add expand/collapse functionality to folders with VS Code-style chevron icons and smooth animations.

## Prerequisites
- Stage 3.5 completed (VS Code-style nesting)
- File tree displays with compact indentation
- All folders currently always expanded

## Implementation Steps

### 1. Add Expanded State Management
Update `src/components/FileTreeNode.tsx` to track expanded state:
```tsx
import { useState } from 'react';
import { ChevronRight, ChevronDown } from 'lucide-react';
import { type FileNode } from '../types/fileSystem';
import { FileIcon } from './FileIcon';

interface FileTreeNodeProps {
  node: FileNode;
  depth?: number;
}

export function FileTreeNode({ node, depth = 0 }: FileTreeNodeProps) {
  const [isExpanded, setIsExpanded] = useState(true); // Default expanded
  const indentWidth = depth * 8;

  const handleToggle = () => {
    if (node.type === 'folder' && node.children) {
      setIsExpanded(!isExpanded);
    }
  };

  // Rest of component...
}
```

### 2. Add Chevron Icons for Folders
Only show chevron for folders with children:
```tsx
{/* Current Node */}
<div 
  className="flex items-center gap-2 px-2 py-1 hover:bg-gray-700 cursor-pointer text-sm min-w-0"
  style={{ paddingLeft: `${8 + indentWidth}px` }}
  onClick={handleToggle}
>
  {/* Chevron Icon (only for folders with children) */}
  {node.type === 'folder' && node.children && node.children.length > 0 && (
    <div className="w-4 h-4 flex items-center justify-center">
      {isExpanded ? (
        <ChevronDown size={12} className="text-gray-400" />
      ) : (
        <ChevronRight size={12} className="text-gray-400" />
      )}
    </div>
  )}
  
  {/* Empty space for files or empty folders */}
  {!(node.type === 'folder' && node.children && node.children.length > 0) && (
    <div className="w-4" />
  )}
  
  <FileIcon 
    type={node.type} 
    extension={node.extension}
    size={16}
  />
  <span 
    className="text-gray-300 truncate flex-1 min-w-0" 
    title={node.name}
  >
    {node.name}
  </span>
</div>
```

### 3. Conditional Children Rendering
Only render children when folder is expanded:
```tsx
{/* Children (only if expanded) */}
{node.children && isExpanded && node.children.map(child => (
  <FileTreeNode 
    key={child.id} 
    node={child} 
    depth={depth + 1}
  />
))}
```

### 4. Add Smooth Animation (Optional)
Add CSS transition for smooth expand/collapse:
```tsx
{/* Children with animation */}
<div className={clsx(
  'transition-all duration-200 ease-in-out overflow-hidden',
  isExpanded ? 'opacity-100' : 'opacity-0 max-h-0'
)}>
  {node.children && isExpanded && node.children.map(child => (
    <FileTreeNode 
      key={child.id} 
      node={child} 
      depth={depth + 1}
    />
  ))}
</div>
```

### 5. Improve Click Interaction
Make only the chevron/folder name clickable, not files:
```tsx
const handleToggle = (e: React.MouseEvent) => {
  if (node.type === 'folder' && node.children) {
    e.stopPropagation(); // Prevent event bubbling
    setIsExpanded(!isExpanded);
  }
};
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] See chevron icons (▶ ▼) next to folders with children
- [ ] Click folder to expand/collapse children
- [ ] Chevron rotates smoothly from right (▶) to down (▼)
- [ ] Only folders with children show chevrons
- [ ] Files and empty folders show no chevron (just spacing)
- [ ] Children appear/disappear when toggling
- [ ] Default state: all folders expanded
- [ ] Hover effects still work
- [ ] No console errors

## Files Modified
- `src/components/FileTreeNode.tsx` - Add expand/collapse functionality

## Expected Result
- **Interactive Folders**: Click to expand/collapse
- **Visual Indicators**: Chevron icons show folder state
- **Clean Layout**: Proper spacing for files vs folders
- **Professional Feel**: Matches VS Code behavior
- **Default Expanded**: All folders start open for immediate visibility

## Key Features
- **Chevron Icons**: ▶ (collapsed) ▼ (expanded)
- **Click to Toggle**: Click folder to expand/collapse
- **Selective Display**: Only folders with children get chevrons
- **Local State**: Each folder manages its own expanded state
- **Smooth Interaction**: Immediate response to clicks

## Next Stage
[Stage 5: File Selection](./stage-5-file-selection.md) - Add file selection with highlighting