import { Bell } from 'lucide-react'
import { phaseLabel } from '@/app/phases'
import { Button } from '@/components/ui/button'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'

/** Placeholder until notifications are built (Phase 09). It never shows a fake count. */
export function NotificationsBell() {
  return (
    <Popover>
      <PopoverTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Notifications" title="Notifications">
          <Bell aria-hidden="true" />
        </Button>
      </PopoverTrigger>
      <PopoverContent align="end" className="w-72 text-sm">
        <p className="font-medium">Notifications</p>
        <p className="mt-1 text-muted-foreground">Notifications arrive in {phaseLabel(9)}.</p>
      </PopoverContent>
    </Popover>
  )
}
