import { Link } from 'react-router-dom'
import { LayoutGrid } from 'lucide-react'

export function Navigation() {
  return (
    <nav className="border-b border-gray-800 bg-gray-950 px-6 py-3">
      <Link to="/" className="flex items-center gap-2.5 w-fit">
        <LayoutGrid size={18} className="text-blue-400" />
        <span className="font-semibold text-gray-100">Knowledge Network Code</span>
        <span className="text-sm text-gray-500">agent orchestration</span>
      </Link>
    </nav>
  )
}
