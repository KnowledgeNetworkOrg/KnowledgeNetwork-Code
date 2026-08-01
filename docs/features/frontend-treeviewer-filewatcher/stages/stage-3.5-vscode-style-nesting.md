# Stage 3.5: VS Code-Style Nesting

## Objective
Fix deep nesting issues by implementing VS Code's actual approach: small indentation and text truncation.

## Prerequisites
- Stage 3 completed (static tree rendering)
- File tree displaying with current 20px indentation
- No console errors

## Problem Analysis

### Current Issues
- **Wide indentation**: 20px per level = only ~12 levels fit in 250px sidebar
- **No text truncation**: Long file names could theoretically overflow
- **Deep nesting unusable**: Level 10+ pushes content near sidebar edge

### VS Code's Actual Solution (User Observation)
1. **Small indentation**: ~8-10px per level (allows ~25+ levels)
2. **Text truncation**: File names truncate with ellipsis (`...`) when too wide
3. **Hover tooltips**: Full name shown on hover
4. **NO horizontal scrollbar**: Users manually resize sidebar if needed
5. **NO compact folders**: User preference against folder compaction

## Implementation Steps

### 1. Reduce Indentation Width
Update `src/components/FileTreeNode.tsx`:
```tsx
// Change from:
const indentWidth = depth * 20; // 20px per level

// To:
const indentWidth = depth * 8; // 8px per level (VS Code-style)
```

### 2. Ensure Text Truncation
Update the file name span in `FileTreeNode.tsx`:
```tsx
<span 
  className="text-gray-300 truncate flex-1 min-w-0" 
  title={node.name}
>
  {node.name}
</span>
```

**Key CSS classes**:
- `truncate` - Adds `text-overflow: ellipsis`
- `flex-1` - Takes available space
- `min-w-0` - Allows shrinking below content width
- `title={node.name}` - Shows full name on hover

### 3. Adjust Container Layout
Ensure parent container allows truncation:
```tsx
<div 
  className="flex items-center gap-2 px-2 py-1 hover:bg-gray-700 cursor-pointer text-sm min-w-0"
  style={{ paddingLeft: `${8 + indentWidth}px` }}
>
```

**Key changes**:
- Add `min-w-0` to container
- Ensure `flex` layout with `gap-2`

### 4. Optional: Add Subtle Indent Guides
Add CSS for visual hierarchy (optional enhancement):
```css
/* Vertical lines connecting parent to children */
.tree-node::before {
  content: '';
  position: absolute;
  left: calc(8px + var(--depth) * 8px - 4px);
  top: 0;
  bottom: 0;
  width: 1px;
  background-color: rgba(255, 255, 255, 0.1);
}
```

## Testing Checklist
- [ ] `npm run dev` runs without errors
- [ ] Navigate to `/code-analysis` page
- [ ] File tree has much smaller indentation (8px vs 20px)
- [ ] Deep nesting now fits comfortably in sidebar
- [ ] Long file names truncate with ellipsis (`...`)
- [ ] Hover over truncated names shows full name in tooltip
- [ ] All icons and styling remain consistent
- [ ] Tree structure still clearly shows hierarchy
- [ ] No visual regressions

## Files Modified
- `src/components/FileTreeNode.tsx` - Reduce indentation, ensure truncation

## Expected Result
- **3x more nesting capacity**: ~25 levels instead of ~12
- **Professional text handling**: Truncation with hover tooltips
- **VS Code-like feel**: Small indents, clean hierarchy
- **No functional changes**: Same tree, better space usage

## Benefits
- **Handles deep projects**: Real-world codebases with 10+ levels
- **Professional UX**: Matches industry standard (VS Code)
- **Better space utilization**: More content visible in same space
- **Prevents overflow**: Long names never break layout

## Next Stage
[Stage 4: Folder Interactions](./stage-4-folder-interactions.md) - Add expand/collapse with chevron icons