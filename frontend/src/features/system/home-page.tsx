import { PingStatus } from '@/features/system/ping-status'

export function HomePage() {
  return (
    <main className="flex min-h-svh flex-col items-center justify-center gap-6 p-6">
      <h1 className="text-4xl font-bold tracking-tight">EventFlow AI</h1>
      <PingStatus />
    </main>
  )
}
