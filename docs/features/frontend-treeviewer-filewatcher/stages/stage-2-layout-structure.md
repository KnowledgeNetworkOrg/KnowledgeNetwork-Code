# Stage 2: Layout Structure

## Objective
Create split layout with collapsible sidebar for the Code Analysis page.

## Prerequisites
- Stage 1 completed (routing working)
- Navigation between pages functional
- No console errors

## Implementation Steps

### 1. Create AppLayout Component
Create `src/components/AppLayout.tsx`:
```tsx
import { ReactNode } from 'react';
import { PanelLeft } from 'lucide-react';
import clsx from 'clsx';

interface AppLayoutProps {
  children: ReactNode;
  sidebar?: ReactNode;
  sidebarOpen?: boolean;
  onToggleSidebar?: () => void;
}

export function AppLayout({ 
  children, 
  sidebar, 
  sidebarOpen = true, 
  onToggleSidebar 
}: AppLayoutProps) {
  return (
    <div className="flex h-screen bg-gray-900">
      {/* Sidebar */}
      {sidebar && (
        <div className={clsx(
          'bg-gray-800 border-r border-gray-700 transition-all duration-300 ease-in-out',
          sidebarOpen ? 'w-64' : 'w-0 overflow-hidden'
        )}>
          {sidebar}
        </div>
      )}
      
      {/* Main Content */}
      <div className="flex-1 flex flex-col overflow-hidden">
        {/* Toolbar */}
        {sidebar && (
          <div className="bg-gray-800 border-b border-gray-700 px-4 py-2 flex items-center">
            <button
              onClick={onToggleSidebar}
              className="p-2 rounded-lg hover:bg-gray-700 text-gray-300 hover:text-white transition-colors"
              title={sidebarOpen ? 'Close sidebar' : 'Open sidebar'}
            >
              <PanelLeft size={18} />
            </button>
          </div>
        )}
        
        {/* Content Area */}
        <div className="flex-1 overflow-auto">
          {children}
        </div>
      </div>
    </div>
  );
}
```

### 2. Create Sidebar Component
Create `src/components/Sidebar.tsx`:
```tsx
import { ReactNode } from 'react';

interface SidebarProps {
  title?: string;
  children: ReactNode;
}

export function Sidebar({ title = "Explorer", children }: SidebarProps) {
  return (
    <div className="h-full flex flex-col">
      {/* Sidebar Header */}
      <div className="p-4 border-b border-gray-700">
        <h2 className="text-lg font-semibold text-white">{title}</h2>
      </div>
      
      {/* Sidebar Content */}
      <div className="flex-1 overflow-auto">
        {children}
      </div>
    </div>
  );
}
```

### 3. Update CodeAnalysisPage to Use Layout
Update `src/pages/CodeAnalysisPage.tsx`:
```tsx
import { useState } from 'react';
import { AppLayout } from '../components/AppLayout';
import { Sidebar } from '../components/Sidebar';

export function CodeAnalysisPage() {
  const [sidebarOpen, setSidebarOpen] = useState(true);

  const sidebarContent = (
    <Sidebar title="File Explorer">
      <div className="p-4 text-gray-400">
        <p className="mb-4">File tree will appear here</p>
        <div className="space-y-2 text-sm">
          <div className="flex items-center gap-2">
            <span>📁</span>
            <span>src/</span>
          </div>
          <div className="flex items-center gap-2 ml-4">
            <span>📁</span>
            <span>components/</span>
          </div>
          <div className="flex items-center gap-2 ml-8">
            <span>📄</span>
            <span>App.tsx</span>
          </div>
          <div className="flex items-center gap-2 ml-4">
            <span>📁</span>
            <span>pages/</span>
          </div>
          <div className="flex items-center gap-2 ml-8">
            <span>📄</span>
            <span>HomePage.tsx</span>
          </div>
        </div>
      </div>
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
            This area will display:
          </p>
          <ul className="space-y-2 text-gray-300">
            <li>• Selected file content</li>
            <li>• C# code analysis results</li>
            <li>• Control flow graphs</li>
            <li>• Interactive code viewer</li>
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
- [ ] See sidebar on the left with "File Explorer" title
- [ ] See placeholder file tree structure
- [ ] Click sidebar toggle button (top-left)
- [ ] Sidebar collapses/expands smoothly
- [ ] Main content area adjusts width automatically
- [ ] Layout is responsive
- [ ] No console errors
- [ ] Navigation still works between pages

## Files Created
- `src/components/AppLayout.tsx` - Reusable layout with sidebar
- `src/components/Sidebar.tsx` - Sidebar container component

## Files Modified
- `src/pages/CodeAnalysisPage.tsx` - Use new layout components

## Expected Result
- Split layout with 250px sidebar (when open)
- Collapsible sidebar with smooth animation
- Responsive main content area
- Toolbar with toggle button
- Placeholder file tree structure
- Professional dark theme styling

## Next Stage
[Stage 3: Static Tree Display](./stage-3-static-tree.md) - Add real file tree with mock data