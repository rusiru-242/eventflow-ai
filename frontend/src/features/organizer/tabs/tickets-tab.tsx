import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2, Trash2 } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'
import { ConfirmDialog } from '@/components/confirm-dialog'
import { FormAlert, FormField } from '@/components/form-field'
import { Section } from '@/components/section'
import { EmptyState, ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { applyApiError } from '@/features/auth/form-errors'
import { useCreateTicketType, useDeleteTicketType, useTicketTypes } from '@/features/events/api'
import { moneySchema } from '@/features/events/schemas'
import type { TabProps } from '@/features/organizer/event-workspace-page'
import { toastMutationError } from '@/features/organizer/feedback'
import { formatMoney } from '@/lib/dates'

const ticketSchema = z.object({
  name: z.string().trim().min(1, 'Enter a name.').max(100, 'Use at most 100 characters.'),
  price: moneySchema,
  capacity: z
    .number({ error: 'Enter a number of seats.' })
    .int('Use a whole number.')
    .min(1, 'At least 1 seat.')
    .max(1_000_000),
})
type TicketValues = z.infer<typeof ticketSchema>

export function TicketsTab({ event }: TabProps) {
  const types = useTicketTypes(event.id)
  const remove = useDeleteTicketType()
  const closed = ['Completed', 'Cancelled', 'Rejected'].includes(event.status)

  return (
    <div className="grid gap-8 lg:grid-cols-[1fr_360px]">
      <Section title="Ticket types" description="An event needs at least one ticket type before it can be published.">
        {types.isPending ? (
          <LoadingState label="Loading ticket types…" />
        ) : types.isError ? (
          <ErrorState error={types.error} onRetry={() => void types.refetch()} />
        ) : types.data.length === 0 ? (
          <EmptyState
            title="No ticket types yet"
            description="Add one with its price and number of seats."
            className="rounded-xl border border-dashed"
          />
        ) : (
          <div className="overflow-x-auto rounded-xl border bg-card">
            <Table aria-label="Ticket types">
              <TableHeader>
                <TableRow>
                  <TableHead>Name</TableHead>
                  <TableHead>Price</TableHead>
                  <TableHead className="text-right">Sold</TableHead>
                  <TableHead className="text-right">Seats</TableHead>
                  <TableHead>
                    <span className="sr-only">Actions</span>
                  </TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {types.data.map((type) => (
                  <TableRow key={type.id}>
                    <TableCell className="font-medium">{type.name}</TableCell>
                    <TableCell>{formatMoney(type.price, type.currency)}</TableCell>
                    <TableCell className="text-right tabular-nums">{type.sold}</TableCell>
                    <TableCell className="text-right tabular-nums">{type.capacity}</TableCell>
                    <TableCell className="text-right">
                      {type.sold === 0 && !closed ? (
                        <ConfirmDialog
                          trigger={
                            <Button variant="ghost" size="icon" aria-label={`Delete ${type.name}`}>
                              <Trash2 aria-hidden="true" />
                            </Button>
                          }
                          title={`Delete “${type.name}”?`}
                          description="Nobody has bought this ticket type yet, so it can be removed."
                          confirmLabel="Delete"
                          destructive
                          onConfirm={() => {
                            remove.mutate(
                              { eventId: event.id, id: type.id },
                              {
                                onSuccess: () => toast.success('Ticket type deleted.'),
                                onError: (error) => {
                                  toastMutationError(error)
                                },
                              },
                            )
                          }}
                        />
                      ) : null}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        )}
      </Section>
      {closed ? null : (
        <Section title="Add a ticket type">
          <TicketForm eventId={event.id} />
        </Section>
      )}
    </div>
  )
}

function TicketForm({ eventId }: { eventId: string }) {
  const create = useCreateTicketType()
  const form = useForm<TicketValues>({
    resolver: zodResolver(ticketSchema),
    defaultValues: { name: '', price: '0', capacity: 100 },
  })
  const { register, formState } = form
  const onSubmit = form.handleSubmit(async (values) => {
    try {
      await create.mutateAsync({
        eventId,
        input: { ...values, currency: null, salesStartsAt: null, salesEndsAt: null },
      })
      form.reset({ name: '', price: '0', capacity: 100 })
      toast.success('Ticket type added.')
    } catch (error) {
      applyApiError(error, form.setError, ['name', 'price', 'capacity'])
    }
  })
  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4 rounded-xl border bg-card p-5">
      <FormAlert message={formState.errors.root?.message} />
      <FormField id="ticket-name" label="Name" error={formState.errors.name?.message} {...register('name')} />
      <FormField
        id="ticket-price"
        label="Price"
        inputMode="decimal"
        description="In the platform currency. 0 makes it free."
        error={formState.errors.price?.message}
        {...register('price')}
      />
      <FormField
        id="ticket-capacity"
        type="number"
        min={1}
        label="Seats"
        error={formState.errors.capacity?.message}
        {...register('capacity', { valueAsNumber: true })}
      />
      <Button type="submit" className="self-start" disabled={formState.isSubmitting}>
        {formState.isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
        Add ticket type
      </Button>
    </form>
  )
}
