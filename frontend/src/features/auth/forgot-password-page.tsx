import { zodResolver } from '@hookform/resolvers/zod'
import { Loader2 } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link } from 'react-router-dom'
import { z } from 'zod'
import { Button } from '@/components/ui/button'
import { emailSchema, forgotPassword } from '@/features/auth/api'
import { AuthLayout } from '@/features/auth/components/auth-layout'
import { FormAlert, FormField } from '@/features/auth/components/form-field'
import { applyApiError } from '@/features/auth/form-errors'

const forgotSchema = z.object({ email: emailSchema })

type ForgotForm = z.infer<typeof forgotSchema>

export function ForgotPasswordPage() {
  const [sentMessage, setSentMessage] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<ForgotForm>({ resolver: zodResolver(forgotSchema), defaultValues: { email: '' } })

  const onSubmit = handleSubmit(async ({ email }) => {
    try {
      setSentMessage(await forgotPassword(email))
    } catch (error) {
      applyApiError(error, setError, ['email'])
    }
  })

  const footer = (
    <Link to="/login" className="font-medium text-primary underline-offset-4 hover:underline">
      Back to sign in
    </Link>
  )

  if (sentMessage) {
    return (
      <AuthLayout title="Check your e-mail" footer={footer}>
        <p role="status" className="text-sm">
          {sentMessage}
        </p>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout
      title="Reset your password"
      description="We will e-mail you a link to choose a new password."
      footer={footer}
    >
      <form noValidate onSubmit={(event) => void onSubmit(event)} className="flex flex-col gap-4">
        <FormAlert message={errors.root?.message} />
        <FormField
          id="email"
          label="E-mail"
          type="email"
          autoComplete="email"
          error={errors.email?.message}
          {...register('email')}
        />
        <Button type="submit" disabled={isSubmitting}>
          {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
          Send reset link
        </Button>
      </form>
    </AuthLayout>
  )
}
