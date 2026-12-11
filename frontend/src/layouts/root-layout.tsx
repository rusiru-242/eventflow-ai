import { Suspense } from 'react'
import { Outlet } from 'react-router-dom'
import { LoadingState } from '@/components/states'
import { Toaster } from '@/components/ui/sonner'
import { TooltipProvider } from '@/components/ui/tooltip'

/** Top of every route: tooltip context, toasts and the page-level loading fallback for lazy chunks. */
export function RootLayout() {
  return (
    <TooltipProvider delayDuration={300}>
      <Suspense fallback={<LoadingState label="Loading page…" className="mx-auto max-w-3xl p-10" />}>
        <Outlet />
      </Suspense>
      <Toaster position="bottom-right" />
    </TooltipProvider>
  )
}
