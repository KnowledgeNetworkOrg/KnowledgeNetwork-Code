import { BrowserRouter as Router, Routes, Route, Navigate } from 'react-router-dom'
import { BoardPage } from './pages/BoardPage'
import { Navigation } from './components/Navigation'

/**
 * The board is the whole application for now. Routing stays in place because the next
 * screens — a card's detail, a live agent run — are separate addresses, not tabs.
 */
function App() {
  return (
    <Router>
      <div className="min-h-screen bg-gray-900">
        <Navigation />
        <Routes>
          <Route path="/" element={<BoardPage />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </div>
    </Router>
  )
}

export default App
