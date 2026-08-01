# Stage 1: Routing Setup

## Objective
Add routing infrastructure and create Code Analysis page route.

## Prerequisites
- Frontend builds successfully
- `npm run dev` works
- Current dashboard page renders

## Implementation Steps

### 1. Install Dependencies
```bash
cd src/frontend
npm install react-router-dom lucide-react clsx
npm install -D @types/react-router-dom
```

### 2. Create Pages Directory
```bash
mkdir src/pages
```

### 3. Create CodeAnalysisPage Component
Create `src/pages/CodeAnalysisPage.tsx`:
```tsx
export function CodeAnalysisPage() {
  return (
    <div className="min-h-screen bg-gray-900 text-white p-8">
      <div className="max-w-6xl mx-auto">
        <h1 className="text-3xl font-bold text-blue-400 mb-4">Code Analysis</h1>
        <p className="text-gray-400 text-lg mb-8">
          File explorer and code analysis will appear here
        </p>
        
        <div className="bg-gray-800 rounded-lg p-6 border border-gray-700">
          <h2 className="text-xl font-semibold mb-4">Coming Soon</h2>
          <ul className="space-y-2 text-gray-300">
            <li>📁 File tree navigation</li>
            <li>🔍 Code analysis results</li>
            <li>📊 Control flow graphs</li>
            <li>⚡ Real-time file watching</li>
          </ul>
        </div>
      </div>
    </div>
  );
}
```

### 4. Create HomePage Component
Move existing App content to `src/pages/HomePage.tsx`:
```tsx
import { useState } from 'react'

export function HomePage() {
  const [connected, setConnected] = useState(false)

  return (
    <div className="min-h-screen bg-gray-900 text-white">
      {/* Move existing App.tsx content here */}
      {/* ... existing dashboard code ... */}
    </div>
  );
}
```

### 5. Update App.tsx with Router
```tsx
import { BrowserRouter as Router, Routes, Route } from 'react-router-dom';
import { HomePage } from './pages/HomePage';
import { CodeAnalysisPage } from './pages/CodeAnalysisPage';
import { Navigation } from './components/Navigation';

function App() {
  return (
    <Router>
      <div className="min-h-screen bg-gray-900">
        <Navigation />
        <Routes>
          <Route path="/" element={<HomePage />} />
          <Route path="/code-analysis" element={<CodeAnalysisPage />} />
        </Routes>
      </div>
    </Router>
  );
}

export default App;
```

### 6. Create Navigation Component
Create `src/components/Navigation.tsx`:
```tsx
import { Link, useLocation } from 'react-router-dom';
import { Home, Code } from 'lucide-react';
import clsx from 'clsx';

export function Navigation() {
  const location = useLocation();
  
  return (
    <nav className="bg-gray-800 border-b border-gray-700 px-6 py-4">
      <div className="flex items-center justify-between">
        <h1 className="text-2xl font-bold text-blue-400">Knowledge Network</h1>
        
        <div className="flex space-x-1">
          <Link
            to="/"
            className={clsx(
              'flex items-center gap-2 px-4 py-2 rounded-lg font-medium transition-colors',
              location.pathname === '/'
                ? 'bg-blue-600 text-white'
                : 'text-gray-300 hover:text-white hover:bg-gray-700'
            )}
          >
            <Home size={18} />
            Dashboard
          </Link>
          <Link
            to="/code-analysis"
            className={clsx(
              'flex items-center gap-2 px-4 py-2 rounded-lg font-medium transition-colors',
              location.pathname === '/code-analysis'
                ? 'bg-blue-600 text-white'
                : 'text-gray-300 hover:text-white hover:bg-gray-700'
            )}
          >
            <Code size={18} />
            Code Analysis
          </Link>
        </div>
      </div>
    </nav>
  );
}
```

### 7. Create Components Directory
```bash
mkdir src/components
```

## Testing Checklist
- [ ] `npm install` completes without errors
- [ ] `npm run dev` starts without errors
- [ ] Navigate to http://localhost:5173/
- [ ] See existing dashboard with navigation bar
- [ ] Click "Code Analysis" tab
- [ ] Navigate to http://localhost:5173/code-analysis
- [ ] See new Code Analysis page
- [ ] Navigation highlights active tab
- [ ] Both pages render correctly
- [ ] No console errors
- [ ] TypeScript compiles without errors

## Files Created/Modified

### New Files
- `src/pages/HomePage.tsx` (moved from App.tsx)
- `src/pages/CodeAnalysisPage.tsx` (new)
- `src/components/Navigation.tsx` (new)

### Modified Files
- `package.json` (new dependencies)
- `src/App.tsx` (router setup)

### Dependencies Added
- `react-router-dom` - Routing
- `lucide-react` - Icons
- `clsx` - Conditional classnames
- `@types/react-router-dom` - TypeScript types

## Expected Result
After completing this stage:
1. Two working routes with navigation
2. Clean separation of pages
3. Consistent styling with existing design
4. Active tab highlighting
5. No breaking changes to existing functionality

## Next Stage
[Stage 2: Layout Structure](./stage-2-layout-structure.md) - Add sidebar layout with proper split view

## Common Issues & Solutions

### Issue: Router not found
**Solution:** Ensure react-router-dom is installed correctly

### Issue: TypeScript errors on router
**Solution:** Install @types/react-router-dom

### Issue: Styling conflicts
**Solution:** Ensure Tailwind classes are consistent with existing design