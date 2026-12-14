import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2 } from 'lucide-react'
import { useMemo, useState, useId } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Section } from '@/components/section'
import { ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { useChangePassword, useUpdateProfile } from '@/features/attendee/api'
import { newPasswordSchema, type MeResponse } from '@/features/auth/api'
import { applyApiError } from '@/features/auth/form-errors'
import { useCurrentUser } from '@/features/auth/session'
import {
  notificationTypeLabel,
  useNotificationPreferences,
  useUpdateNotificationPreferences,
} from '@/features/notifications/api'
import type { NotificationChannel, NotificationPreferences } from '@/lib/api/types'
import { usePageMeta } from '@/lib/seo'

/** /app/profile: name and time zone, password, and which notifications arrive in-app and by e-mail. */
export function ProfilePage() {
  usePageMeta({ title: 'Profile' })
  const me = useCurrentUser()
  return (
    <>
      <PageHeader title="Profile" description="Your details, your password and how we notify you." />
      {me.isPending ? (
        <LoadingState label="Loading your profile…" />
      ) : me.isError ? (
        <ErrorState error={me.error} onRetry={() => void me.refetch()} retrying={me.isFetching} />
      ) : (
        <div className="grid gap-8 lg:grid-cols-2">
          <Section title="Your details" description={`Signed in as ${me.data.email}.`}>
            <ProfileForm me={me.data} />
          </Section>
          <Section title="Password" description="Changing it signs you out everywhere; sign in again with the new one.">
            <PasswordForm />
          </Section>
          <Section
            title="Notifications"
            description="Choose what reaches you in the app and by e-mail."
            className="lg:col-span-2"
          >
            <PreferencesMatrix />
          </Section>
        </div>
      )}
    </>
  )
}

const profileSchema = z.object({
  firstName: z.string().trim().min(1, 'Enter your first name.').max(100, 'Use at most 100 characters.'),
  lastName: z.string().trim().min(1, 'Enter your last name.').max(100, 'Use at most 100 characters.'),
  timeZone: z.string().min(1, 'Choose a time zone.'),
})

type ProfileValues = z.infer<typeof profileSchema>

function timeZones(current: string): string[] {
  const all = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : []
  return all.includes(current) ? all : [current, ...all]
}

const selectClass =
  'h-9 w-full rounded-md border border-input bg-transparent px-3 text-sm shadow-xs outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50 aria-invalid:border-destructive dark:bg-input/30'

function ProfileForm({ me }: { me: MeResponse }) {
  const update = useUpdateProfile()
  const zones = useMemo(() => timeZones(me.timeZone), [me.timeZone])
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting, isDirty },
    reset,
  } = useForm<ProfileValues>({
    resolver: zodResolver(profileSchema),
    defaultValues: { firstName: me.firstName, lastName: me.lastName, timeZone: me.timeZone },
  })

  const onSubmit = handleSubmit(async (values) => {
    try {
      await update.mutateAsync(values)
      reset(values)
      toast.success('Profile saved.')
    } catch (error) {
      applyApiError(error, setError, ['firstName', 'lastName', 'timeZone'])
    }
  })

  return (
    <form
      noValidate
      onSubmit={(event) => void onSubmit(event)}
      className="flex flex-col gap-4 rounded-xl border bg-card p-5"
    >
      <FormAlert message={errors.root?.message} />
      <div className="grid gap-4 sm:grid-cols-2">
        <FormField
          id="first-name"
          label="First name"
          autoComplete="given-name"
          error={errors.firstName?.message}
          {...register('firstName')}
        />
        <FormField
          id="last-name"
          label="Last name"
          autoComplete="family-name"
          error={errors.lastName?.message}
          {...register('lastName')}
        />
      </div>
      <div className="flex flex-col gap-2">
        <Label htmlFor="time-zone">Time zone</Label>
        <select id="time-zone" className={selectClass} {...register('timeZone')}>
          {zones.map((zone) => (
            <option key={zone} value={zone}>
              {zone}
            </option>
          ))}
        </select>
      </div>
      <Button type="submit" className="self-start" disabled={isSubmitting || !isDirty}>
        {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
        Save details
      </Button>
    </form>
  )
}

const passwordSchema = z
  .object({
    currentPassword: z.string().min(1, 'Enter your current password.'),
    newPassword: newPasswordSchema,
    confirmPassword: z.string(),
  })
  .refine((values) => values.newPassword === values.confirmPassword, {
    path: ['confirmPassword'],
    error: 'The passwords do not match.',
  })

type PasswordValues = z.infer<typeof passwordSchema>

function PasswordForm() {
  const change = useChangePassword()
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<PasswordValues>({
    resolver: zodResolver(passwordSchema),
    defaultValues: { currentPassword: '', newPassword: '', confirmPassword: '' },
  })

  const onSubmit = handleSubmit(async ({ currentPassword, newPassword }) => {
    try {
      await change.mutateAsync({ currentPassword, newPassword })
      toast.success('Password changed. Sign in with your new password.')
    } catch (error) {
      applyApiError(error, setError, ['currentPassword', 'newPassword'])
    }
  })

  return (
    <form
      noValidate
      onSubmit={(event) => void onSubmit(event)}
      className="flex flex-col gap-4 rounded-xl border bg-card p-5"
    >
      <FormAlert message={errors.root?.message} />
      <FormField
        id="current-password"
        label="Current password"
        type="password"
        autoComplete="current-password"
        error={errors.currentPassword?.message}
        {...register('currentPassword')}
      />
      <FormField
        id="new-password"
        label="New password"
        type="password"
        autoComplete="new-password"
        error={errors.newPassword?.message}
        {...register('newPassword')}
      />
      <FormField
        id="confirm-password"
        label="Repeat the new password"
        type="password"
        autoComplete="new-password"
        error={errors.confirmPassword?.message}
        {...register('confirmPassword')}
      />
      <Button type="submit" className="self-start" disabled={isSubmitting}>
        {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
        Change password
      </Button>
    </form>
  )
}

const CHANNEL_LABELS: Record<NotificationChannel, string> = { InApp: 'In the app', Email: 'E-mail', Push: 'Push' }

type Matrix = Record<string, boolean>

const key = (channel: NotificationChannel, type: string) => `${channel}|${type}`

function toMatrix(preferences: NotificationPreferences): Matrix {
  return Object.fromEntries(preferences.items.map((item) => [key(item.channel, item.type), item.enabled]))
}

/** The type × channel matrix. Saving sends only what changed; the answer replaces the matrix. */
export function PreferencesMatrix() {
  const preferences = useNotificationPreferences()
  if (preferences.isPending) return <LoadingState label="Loading notification settings…" />
  if (preferences.isError)
    return (
      <ErrorState
        error={preferences.error}
        onRetry={() => void preferences.refetch()}
        retrying={preferences.isFetching}
      />
    )
  return <PreferencesForm key={JSON.stringify(preferences.data.items)} preferences={preferences.data} />
}

function PreferencesForm({ preferences }: { preferences: NotificationPreferences }) {
  const save = useUpdateNotificationPreferences()
  const saved = useMemo(() => toMatrix(preferences), [preferences])
  const [values, setValues] = useState<Matrix>(saved)
  const id = useId()
  const types = preferences.types.filter((type) => type !== '*')
  const changes = Object.entries(values).filter(([k, enabled]) => saved[k] !== enabled)

  return (
    <div className="flex flex-col gap-4">
      <div className="overflow-x-auto rounded-xl border bg-card">
        <table className="w-full min-w-[28rem] text-sm">
          <caption className="sr-only">Notification settings by type and channel</caption>
          <thead>
            <tr className="border-b text-left">
              <th scope="col" className="p-3 font-medium">
                Notification
              </th>
              {preferences.channels.map((channel) => (
                <th key={channel} scope="col" className="w-28 p-3 text-center font-medium">
                  {CHANNEL_LABELS[channel]}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y">
            {types.map((type) => (
              <tr key={type}>
                <th scope="row" className="p-3 text-left font-normal">
                  {notificationTypeLabel(type)}
                </th>
                {preferences.channels.map((channel) => {
                  const k = key(channel, type)
                  return (
                    <td key={channel} className="p-3 text-center">
                      <Checkbox
                        id={`${id}-${k}`}
                        aria-label={`${CHANNEL_LABELS[channel]}: ${notificationTypeLabel(type)}`}
                        checked={values[k] ?? false}
                        onCheckedChange={(checked) => {
                          setValues((current) => ({ ...current, [k]: checked === true }))
                        }}
                      />
                    </td>
                  )
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Button
          disabled={changes.length === 0 || save.isPending}
          onClick={() => {
            save.mutate(
              {
                items: changes.map(([k, enabled]) => {
                  const [channel, type] = k.split('|') as [NotificationChannel, string]
                  return { channel, type, enabled }
                }),
              },
              {
                onSuccess: () => toast.success('Notification settings saved.'),
                onError: () => toast.error('The settings could not be saved. Try again.'),
              },
            )
          }}
        >
          {save.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Save notification settings
        </Button>
        {changes.length > 0 ? (
          <Button
            variant="ghost"
            onClick={() => {
              setValues(saved)
            }}
          >
            Undo changes
          </Button>
        ) : null}
        <p className="text-xs text-muted-foreground">
          Push applies to phones registered by the mobile app; delivery is not switched on yet.
        </p>
      </div>
    </div>
  )
}
