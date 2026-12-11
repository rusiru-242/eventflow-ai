import type { ComponentProps } from 'react'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { cn } from '@/lib/utils'

interface FieldShellProps {
  id: string
  label: string
  error?: string | undefined
  description?: string | undefined
  className?: string | undefined
  children: (aria: { 'aria-invalid'?: true; 'aria-describedby'?: string }) => React.ReactNode
}

function FieldShell({ id, label, error, description, className, children }: FieldShellProps) {
  const errorId = `${id}-error`
  const descriptionId = `${id}-description`
  const describedBy = [description ? descriptionId : null, error ? errorId : null].filter(Boolean).join(' ')
  return (
    <div className={cn('flex flex-col gap-2', className)}>
      <Label htmlFor={id}>{label}</Label>
      {children({
        ...(error ? { 'aria-invalid': true as const } : {}),
        ...(describedBy ? { 'aria-describedby': describedBy } : {}),
      })}
      {description ? (
        <p id={descriptionId} className="text-xs text-muted-foreground">
          {description}
        </p>
      ) : null}
      {error ? (
        <p id={errorId} className="text-sm text-destructive">
          {error}
        </p>
      ) : null}
    </div>
  )
}

interface FormFieldProps extends Omit<ComponentProps<'input'>, 'id'> {
  id: string
  label: string
  error?: string | undefined
  description?: string | undefined
}

/**
 * A labelled input for React Hook Form (`{...register('name')}`) with the Zod/API error wired to
 * aria-invalid and aria-describedby.
 */
export function FormField({ id, label, error, description, className, ...inputProps }: FormFieldProps) {
  return (
    <FieldShell id={id} label={label} error={error} description={description} className={className}>
      {(aria) => <Input id={id} {...aria} {...inputProps} />}
    </FieldShell>
  )
}

interface TextareaFieldProps extends Omit<ComponentProps<'textarea'>, 'id'> {
  id: string
  label: string
  error?: string | undefined
  description?: string | undefined
}

/** Multi-line variant of FormField. */
export function TextareaField({ id, label, error, description, className, ...props }: TextareaFieldProps) {
  return (
    <FieldShell id={id} label={label} error={error} description={description} className={className}>
      {(aria) => <Textarea id={id} {...aria} {...props} />}
    </FieldShell>
  )
}

/** A form-level error (the API's message), announced to screen readers. */
export function FormAlert({ message }: { message: string | undefined }) {
  if (!message) return null
  return (
    <p
      role="alert"
      className="rounded-md border border-destructive/30 bg-status-danger px-3 py-2 text-sm text-status-danger-foreground"
    >
      {message}
    </p>
  )
}
