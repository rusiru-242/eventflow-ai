import { zodResolver } from '@hookform/resolvers/zod'
import { CheckCircle2, Loader2 } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'
import { FormAlert, FormField, TextareaField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Button } from '@/components/ui/button'
import { emailSchema } from '@/features/auth/api'
import { applyApiError } from '@/features/auth/form-errors'
import { useSubmitContact } from '@/features/public/api'
import { ApiError } from '@/lib/api-client'
import { usePageMeta } from '@/lib/seo'

const contactSchema = z.object({
  name: z.string().trim().min(1, 'Enter your name.').max(200, 'Use at most 200 characters.'),
  email: emailSchema,
  subject: z.string().trim().min(1, 'Enter a subject.').max(200, 'Use at most 200 characters.'),
  message: z.string().trim().min(1, 'Enter a message.').max(10_000, 'Use at most 10,000 characters.'),
  website: z.string().max(500).optional(),
})

type ContactForm = z.infer<typeof contactSchema>

export function ContactPage() {
  usePageMeta({ title: 'Contact', description: 'Questions about EventFlow AI or an event? Send us a message.' })
  const submit = useSubmitContact()
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<ContactForm>({
    resolver: zodResolver(contactSchema),
    defaultValues: { name: '', email: '', subject: '', message: '', website: '' },
  })

  const onSubmit = handleSubmit(async (values) => {
    try {
      await submit.mutateAsync({ ...values, website: values.website || null })
      reset()
    } catch (error) {
      if (error instanceof ApiError && error.status === 429) {
        const wait = error.retryAfterSeconds ? ` in ${String(error.retryAfterSeconds)} seconds` : ' in a minute'
        setError('root', { message: `You have sent several messages. Try again${wait}.` })
      } else {
        applyApiError(error, setError, ['name', 'email', 'subject', 'message'])
      }
    }
  })

  return (
    <div className="mx-auto flex max-w-(--container-content) flex-col gap-8 px-4 py-10 sm:px-6">
      <PageHeader
        title="Contact"
        description="Questions about the platform or an event? Our team reads every message and replies by e-mail."
      />
      <div className="max-w-2xl rounded-xl border bg-card p-6 shadow-card">
        {submit.isSuccess ? (
          <div role="status" className="flex flex-col items-start gap-3">
            <CheckCircle2 className="size-6 text-primary" aria-hidden="true" />
            <p className="font-medium">Thank you, your message has been received.</p>
            <p className="text-sm text-muted-foreground">We reply to the e-mail address you gave.</p>
            <Button
              variant="outline"
              onClick={() => {
                submit.reset()
              }}
            >
              Send another message
            </Button>
          </div>
        ) : (
          <form noValidate onSubmit={(event) => void onSubmit(event)} className="flex flex-col gap-4">
            <FormAlert message={errors.root?.message} />
            <div className="grid gap-4 sm:grid-cols-2">
              <FormField
                id="contact-name"
                label="Name"
                autoComplete="name"
                error={errors.name?.message}
                {...register('name')}
              />
              <FormField
                id="contact-email"
                label="E-mail"
                type="email"
                autoComplete="email"
                error={errors.email?.message}
                {...register('email')}
              />
            </div>
            <FormField id="contact-subject" label="Subject" error={errors.subject?.message} {...register('subject')} />
            <TextareaField
              id="contact-message"
              label="Message"
              rows={6}
              error={errors.message?.message}
              {...register('message')}
            />
            {/* Honeypot: hidden from people and assistive technology; bots that fill it in are ignored. */}
            <div aria-hidden="true" className="absolute -left-[10000px] h-px w-px overflow-hidden">
              <label htmlFor="contact-website">Website</label>
              <input id="contact-website" type="text" tabIndex={-1} autoComplete="off" {...register('website')} />
            </div>
            <Button type="submit" className="self-start" disabled={isSubmitting}>
              {isSubmitting ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Send message
            </Button>
          </form>
        )}
      </div>
    </div>
  )
}
