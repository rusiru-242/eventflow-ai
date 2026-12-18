import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { ErrorState, LoadingState } from '@/components/states'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { useSaveSettings, useSettings } from '@/features/admin/api'
import { settingError } from '@/features/admin/validation'
import { isStale } from '@/features/organizer/feedback'
import type { Setting, SettingChange } from '@/lib/api/types'
import { describeError } from '@/lib/errors'
import { usePageMeta } from '@/lib/seo'

/** /admin/settings: the few platform settings an administrator may change. */
export function SettingsPage() {
  usePageMeta({ title: 'System settings' })
  const settings = useSettings()
  return (
    <>
      <PageHeader title="System settings" description="Every change is audited." />
      {settings.isPending ? (
        <LoadingState label="Loading settings…" rows={5} />
      ) : settings.isError ? (
        <ErrorState error={settings.error} onRetry={() => void settings.refetch()} />
      ) : (
        <SettingsForm
          key={settings.dataUpdatedAt}
          settings={settings.data.settings}
          etag={settings.data.etag}
          onReload={() => void settings.refetch()}
        />
      )}
    </>
  )
}

function SettingsForm({ settings, etag, onReload }: { settings: Setting[]; etag: string; onReload: () => void }) {
  const save = useSaveSettings()
  const [initial] = useState(() => Object.fromEntries(settings.map((s) => [s.key, String(s.value)])))
  const [values, setValues] = useState(initial)
  const [submitted, setSubmitted] = useState(false)
  const [failure, setFailure] = useState<string>()
  const [stale, setStale] = useState(false)
  const changed = settings.filter((s) => !s.readOnly && values[s.key] !== initial[s.key])

  const set = (key: string, value: string) => {
    setValues((v) => ({ ...v, [key]: value }))
  }

  const submit = async () => {
    setSubmitted(true)
    setFailure(undefined)
    if (changed.some((s) => settingError(s, values[s.key] ?? ''))) return
    const changes: SettingChange[] = changed.map((s) => {
      const text = values[s.key] ?? ''
      const value = s.type === 'integer' ? Number(text) : s.type === 'boolean' ? text === 'true' : text.trim()
      return { key: s.key, value }
    })
    try {
      await save.mutateAsync({ changes, etag })
      toast.success('Settings saved')
    } catch (error) {
      if (isStale(error)) {
        setStale(true)
        return
      }
      const { title, detail } = describeError(error)
      setFailure(detail ?? title)
    }
  }

  return (
    <form
      noValidate
      className="flex max-w-2xl flex-col gap-5 rounded-xl border bg-card p-5"
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
    >
      <FormAlert message={failure} />
      {stale ? (
        <div
          role="alert"
          className="flex flex-wrap items-center gap-3 rounded-lg border border-destructive/40 bg-destructive/5 p-3 text-sm"
        >
          <span>These settings were changed by someone else since you opened them. Nothing was saved.</span>
          <Button type="button" size="sm" variant="outline" onClick={onReload}>
            Reload the latest settings
          </Button>
        </div>
      ) : null}
      {settings.map((setting) =>
        setting.type === 'boolean' ? (
          <div key={setting.key} className="flex items-start justify-between gap-4">
            <div className="flex flex-col gap-1">
              <Label htmlFor={setting.key}>{setting.label}</Label>
              <p id={`${setting.key}-description`} className="text-xs text-muted-foreground">
                {setting.description}
              </p>
            </div>
            <Switch
              id={setting.key}
              aria-describedby={`${setting.key}-description`}
              disabled={setting.readOnly}
              checked={values[setting.key] === 'true'}
              onCheckedChange={(on) => {
                set(setting.key, String(on))
              }}
            />
          </div>
        ) : (
          <FormField
            key={setting.key}
            id={setting.key}
            label={setting.label}
            description={setting.description}
            type={setting.type === 'integer' ? 'number' : setting.type === 'email' ? 'email' : 'text'}
            readOnly={setting.readOnly}
            value={values[setting.key] ?? ''}
            error={submitted ? settingError(setting, values[setting.key] ?? '') : undefined}
            onChange={(e) => {
              set(setting.key, e.target.value)
            }}
          />
        ),
      )}
      <div>
        <Button type="submit" disabled={changed.length === 0 || save.isPending}>
          {save.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Save settings
        </Button>
      </div>
    </form>
  )
}
