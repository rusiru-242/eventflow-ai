import type { ColumnDef } from '@tanstack/react-table'
import { Bell, ListChecks, Plus } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { PHASES } from '@/app/phases'
import { AppLogo } from '@/components/app-logo'
import { ComingSoon } from '@/components/coming-soon'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { DataTable } from '@/components/data-table'
import { FormAlert, FormField, TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { StatCard } from '@/components/stat-card'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { StatusBadge } from '@/components/status-badge'
import { ThemeToggle } from '@/components/theme-toggle'
import { Avatar, AvatarFallback } from '@/components/ui/avatar'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardFooter, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/checkbox'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog'
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { Label } from '@/components/ui/label'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'
import { RadioGroup, RadioGroupItem } from '@/components/ui/radio-group'
import { ScrollArea } from '@/components/ui/scroll-area'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Separator } from '@/components/ui/separator'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle, SheetTrigger } from '@/components/ui/sheet'
import { Skeleton } from '@/components/ui/skeleton'
import { Switch } from '@/components/ui/switch'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { ApiError } from '@/lib/api-client'
import { STATUS_TONES, statusTone, type StatusDomain } from '@/lib/statuses'
import { cn } from '@/lib/utils'

/* Developer UI catalogue (/dev/ui). Development builds only: the route and this chunk are not in production. */

const COLOR_PAIRS = [
  ['background', 'foreground'],
  ['card', 'card-foreground'],
  ['primary', 'primary-foreground'],
  ['secondary', 'secondary-foreground'],
  ['muted', 'muted-foreground'],
  ['accent', 'accent-foreground'],
  ['destructive', 'destructive-foreground'],
  ['success', 'success-foreground'],
  ['warning', 'warning-foreground'],
  ['info', 'info-foreground'],
  ['sidebar', 'sidebar-foreground'],
] as const

const TYPE_SCALE = [
  'text-xs',
  'text-sm',
  'text-base',
  'text-lg',
  'text-xl',
  'text-2xl',
  'text-3xl',
  'text-display',
] as const

const DOMAINS = Object.keys(STATUS_TONES) as StatusDomain[]

function Swatches({ theme }: { theme: 'light' | 'dark' }) {
  return (
    <div className={cn(theme, 'flex flex-col gap-2 rounded-xl border bg-background p-4 text-foreground')}>
      <p className="text-sm font-medium capitalize">{theme}</p>
      <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
        {COLOR_PAIRS.map(([bg, fg]) => (
          <div
            key={bg}
            className="flex h-16 flex-col justify-between rounded-md border p-2 text-xs"
            style={{ background: `var(--${bg})`, color: `var(--${fg})` }}
          >
            <span className="font-semibold">Aa</span>
            <span className="font-mono">{bg}</span>
          </div>
        ))}
      </div>
    </div>
  )
}

function Badges({ theme }: { theme: 'light' | 'dark' }) {
  return (
    <div className={cn(theme, 'flex flex-col gap-4 rounded-xl border bg-background p-4 text-foreground')}>
      <p className="text-sm font-medium capitalize">{theme}</p>
      {DOMAINS.map((domain) => (
        <div key={domain} className="flex flex-col gap-1.5">
          <p className="font-mono text-xs text-muted-foreground">{domain}</p>
          <div className="flex flex-wrap gap-1.5">
            {Object.keys(STATUS_TONES[domain]).map((status) => (
              <StatusBadge key={status} domain={domain} status={status as never} />
            ))}
          </div>
        </div>
      ))}
    </div>
  )
}

interface ToneRow {
  domain: string
  status: string
  tone: string
}

const toneRows: ToneRow[] = DOMAINS.flatMap((domain) =>
  Object.keys(STATUS_TONES[domain]).map((status) => ({ domain, status, tone: statusTone(domain, status) })),
)

const toneColumns: ColumnDef<ToneRow>[] = [
  { accessorKey: 'domain', header: 'Domain' },
  { accessorKey: 'status', header: 'Status' },
  { accessorKey: 'tone', header: 'Tone' },
]

export function DevUiPage() {
  const [page, setPage] = useState(1)
  const pageSize = 8

  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-12 p-6 lg:p-10">
      <PageHeader
        title="Design system"
        description="Tokens, typography and every component. Development builds only."
        actions={<ThemeToggle />}
      />

      <Section title="Colour tokens" description="Each tile shows a background with its paired text colour.">
        <div className="grid gap-4 lg:grid-cols-2">
          <Swatches theme="light" />
          <Swatches theme="dark" />
        </div>
      </Section>

      <Section title="Typography" description="Inter Variable for text, JetBrains Mono Variable for codes and IDs.">
        <div className="flex flex-col gap-2 rounded-xl border bg-card p-6">
          {TYPE_SCALE.map((size) => (
            <p key={size} className={cn(size, 'truncate')}>
              <span className="mr-3 font-mono text-xs text-muted-foreground">{size}</span>
              Plan events with AI. Decide with your team.
            </p>
          ))}
          <p className="font-mono text-sm">evt_01J9Z4·events.read_own·Asia/Colombo</p>
        </div>
      </Section>

      <Section title="Radius and elevation">
        <div className="flex flex-wrap gap-4">
          {(['rounded-sm', 'rounded-md', 'rounded-lg', 'rounded-xl', 'rounded-2xl'] as const).map((r) => (
            <div key={r} className={cn(r, 'flex size-24 items-end border bg-card p-2 font-mono text-xs shadow-card')}>
              {r}
            </div>
          ))}
          <div className="flex size-24 items-end rounded-xl bg-popover p-2 font-mono text-xs shadow-overlay">
            overlay
          </div>
        </div>
      </Section>

      <Section
        title="Status badges"
        description="One mapping for every status the API can return: tone, icon and text."
      >
        <div className="grid gap-4 lg:grid-cols-2">
          <Badges theme="light" />
          <Badges theme="dark" />
        </div>
      </Section>

      <Section title="Buttons">
        <div className="flex flex-wrap items-center gap-2">
          <Button>Default</Button>
          <Button variant="secondary">Secondary</Button>
          <Button variant="outline">Outline</Button>
          <Button variant="ghost">Ghost</Button>
          <Button variant="link">Link</Button>
          <Button variant="destructive">Destructive</Button>
          <Button size="sm">
            <Plus aria-hidden="true" />
            Small
          </Button>
          <Button size="lg">Large</Button>
          <Button size="icon" aria-label="Notifications">
            <Bell aria-hidden="true" />
          </Button>
          <Button disabled>Disabled</Button>
        </div>
      </Section>

      <Section title="Form controls">
        <div className="grid gap-6 rounded-xl border bg-card p-6 md:grid-cols-2">
          <FormField
            id="dev-name"
            label="Event name"
            placeholder="Annual conference"
            description="Shown to attendees."
          />
          <FormField
            id="dev-email"
            label="E-mail"
            type="email"
            error="Enter a valid e-mail address."
            defaultValue="not-an-email"
          />
          <TextareaField id="dev-notes" label="Notes" placeholder="Anything the planners should know" />
          <div className="flex flex-col gap-2">
            <Label htmlFor="dev-select">Category</Label>
            <Select>
              <SelectTrigger id="dev-select" className="w-full">
                <SelectValue placeholder="Choose a category" />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="conference">Conference</SelectItem>
                <SelectItem value="workshop">Workshop</SelectItem>
                <SelectItem value="seminar">Seminar</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div className="flex items-center gap-2">
            <Checkbox id="dev-check" />
            <Label htmlFor="dev-check">Send reminders</Label>
          </div>
          <div className="flex items-center gap-2">
            <Switch id="dev-switch" />
            <Label htmlFor="dev-switch">Public event</Label>
          </div>
          <RadioGroup defaultValue="online" aria-label="Format" className="flex gap-4">
            <div className="flex items-center gap-2">
              <RadioGroupItem id="dev-online" value="online" />
              <Label htmlFor="dev-online">Online</Label>
            </div>
            <div className="flex items-center gap-2">
              <RadioGroupItem id="dev-onsite" value="onsite" />
              <Label htmlFor="dev-onsite">On site</Label>
            </div>
          </RadioGroup>
          <FormAlert message="Example form-level error from the API." />
        </div>
      </Section>

      <Section title="Overlays">
        <div className="flex flex-wrap gap-2">
          <Dialog>
            <DialogTrigger asChild>
              <Button variant="outline">Dialog</Button>
            </DialogTrigger>
            <DialogContent>
              <DialogHeader>
                <DialogTitle>Dialog title</DialogTitle>
                <DialogDescription>Dialogs trap focus and close with Escape.</DialogDescription>
              </DialogHeader>
              <DialogFooter>
                <Button>Done</Button>
              </DialogFooter>
            </DialogContent>
          </Dialog>
          <ConfirmDialog
            trigger={<Button variant="outline">Confirm dialog</Button>}
            title="Cancel this event?"
            description="Attendees are notified and their tickets are cancelled."
            confirmLabel="Cancel event"
            cancelLabel="Keep event"
            destructive
            onConfirm={() => {
              toast.success('Confirmed')
            }}
          />
          <Sheet>
            <SheetTrigger asChild>
              <Button variant="outline">Sheet</Button>
            </SheetTrigger>
            <SheetContent>
              <SheetHeader>
                <SheetTitle>Sheet</SheetTitle>
                <SheetDescription>Used for the mobile navigation.</SheetDescription>
              </SheetHeader>
            </SheetContent>
          </Sheet>
          <Popover>
            <PopoverTrigger asChild>
              <Button variant="outline">Popover</Button>
            </PopoverTrigger>
            <PopoverContent className="text-sm">Popover content.</PopoverContent>
          </Popover>
          <Tooltip>
            <TooltipTrigger asChild>
              <Button variant="outline">Tooltip</Button>
            </TooltipTrigger>
            <TooltipContent>Tooltip text</TooltipContent>
          </Tooltip>
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="outline">Dropdown</Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent>
              <DropdownMenuLabel>Actions</DropdownMenuLabel>
              <DropdownMenuSeparator />
              <DropdownMenuItem>Edit</DropdownMenuItem>
              <DropdownMenuItem>Duplicate</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
          <Button
            variant="outline"
            onClick={() => {
              toast('Saved', { description: 'Toasts are announced to screen readers.' })
            }}
          >
            Toast
          </Button>
        </div>
      </Section>

      <Section title="Display">
        <div className="grid gap-6 lg:grid-cols-2">
          <Card>
            <CardHeader>
              <CardTitle>Card</CardTitle>
              <CardDescription>Header, content and footer.</CardDescription>
            </CardHeader>
            <CardContent className="flex flex-wrap items-center gap-2">
              <Badge>Badge</Badge>
              <Badge variant="secondary">Secondary</Badge>
              <Badge variant="outline">Outline</Badge>
              <Avatar>
                <AvatarFallback>EF</AvatarFallback>
              </Avatar>
            </CardContent>
            <CardFooter>
              <Separator />
            </CardFooter>
          </Card>
          <Tabs defaultValue="one" className="rounded-xl border bg-card p-4">
            <TabsList>
              <TabsTrigger value="one">Overview</TabsTrigger>
              <TabsTrigger value="two">Details</TabsTrigger>
            </TabsList>
            <TabsContent value="one" className="text-sm">
              Tabs switch content without leaving the page.
            </TabsContent>
            <TabsContent value="two" className="text-sm">
              Second tab.
            </TabsContent>
          </Tabs>
          <ScrollArea className="h-32 rounded-xl border bg-card p-4">
            {Object.entries(PHASES).map(([number, name]) => (
              <p key={number} className="text-sm">
                Phase {number}: {name}
              </p>
            ))}
          </ScrollArea>
          <div className="flex flex-col gap-2 rounded-xl border bg-card p-4">
            <Skeleton className="h-4 w-2/3" />
            <Skeleton className="h-4 w-1/2" />
            <Skeleton className="h-4 w-3/4" />
          </div>
        </div>
      </Section>

      <Section title="Composites">
        <div className="grid gap-6 lg:grid-cols-2">
          <StatCard
            label="Status values mapped"
            value={toneRows.length}
            icon={ListChecks}
            hint="From the shared status mapping"
          />
          <div className="flex items-center rounded-xl border bg-card p-6">
            <AppLogo />
          </div>
          <div className="rounded-xl border bg-card">
            <EmptyState
              title="No events yet"
              description="Events you create appear here."
              action={<Button size="sm">Create event</Button>}
            />
          </div>
          <div className="rounded-xl border bg-card">
            <ErrorState
              error={new ApiError('The service is unavailable.', 503, { detail: 'Try again in a minute.' })}
              onRetry={() => undefined}
            />
          </div>
          <div className="rounded-xl border bg-card">
            <LoadingState />
          </div>
          <ComingSoon phase={10} aiPhase={13} />
        </div>
      </Section>

      <Section
        title="Data table"
        description="The status mapping itself, paged locally to show the pagination controls."
      >
        <DataTable
          caption="Status mapping"
          columns={toneColumns}
          data={toneRows.slice((page - 1) * pageSize, page * pageSize)}
          pagination={{ page, pageSize, totalCount: toneRows.length, onPageChange: setPage }}
        />
        <div className="grid gap-6 lg:grid-cols-3">
          <DataTable caption="Loading example" columns={toneColumns} data={undefined} isLoading />
          <DataTable caption="Empty example" columns={toneColumns} data={[]} emptyTitle="No rows" />
          <DataTable
            caption="Error example"
            columns={toneColumns}
            data={undefined}
            error={new ApiError('Could not load the rows.', 500)}
            onRetry={() => undefined}
          />
        </div>
      </Section>
    </div>
  )
}
