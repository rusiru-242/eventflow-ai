import { AlertCircle, CheckCircle2, Loader2, RefreshCw } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { usePing } from '@/features/system/api'

export function PingStatus() {
  const { data, error, isPending, isError, isFetching, refetch } = usePing()

  if (isPending) {
    return (
      <p role="status" className="flex items-center gap-2 text-muted-foreground">
        <Loader2 className="animate-spin" aria-hidden="true" />
        Contacting the API…
      </p>
    )
  }

  if (isError) {
    return (
      <div role="alert" className="flex flex-col items-center gap-3 text-destructive">
        <p className="flex items-center gap-2">
          <AlertCircle aria-hidden="true" />
          API unavailable: {error.message}
        </p>
        <Button variant="outline" onClick={() => void refetch()} disabled={isFetching}>
          <RefreshCw className={isFetching ? 'animate-spin' : undefined} aria-hidden="true" />
          Retry
        </Button>
      </div>
    )
  }

  return (
    <div role="status" className="flex flex-col items-center gap-1">
      <p className="flex items-center gap-2 text-green-700 dark:text-green-400">
        <CheckCircle2 aria-hidden="true" />
        API status: {data.status}
      </p>
      <p className="text-sm text-muted-foreground">
        Version {data.version} · {new Date(data.timestampUtc).toLocaleString()}
      </p>
    </div>
  )
}
