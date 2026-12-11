import { Link } from 'react-router-dom'
import { Button } from '@/components/ui/button'
import { PingStatus } from '@/features/system/ping-status'
import { useAuthStore } from '@/stores/auth-store'

export function HomePage() {
  const status = useAuthStore((state) => state.status)

  return (
    <main className="flex min-h-svh flex-col items-center justify-center gap-6 p-6">
      <h1 className="text-4xl font-bold tracking-tight">EventFlow AI</h1>
      <PingStatus />
      <nav aria-label="Account" className="flex gap-3">
        {status === 'authenticated' ? (
          <Button asChild>
            <Link to="/me">My account</Link>
          </Button>
        ) : status === 'anonymous' ? (
          <>
            <Button asChild>
              <Link to="/login">Sign in</Link>
            </Button>
            <Button asChild variant="outline">
              <Link to="/register">Create an account</Link>
            </Button>
          </>
        ) : null}
      </nav>
    </main>
  )
}
