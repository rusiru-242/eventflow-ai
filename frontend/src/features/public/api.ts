import { useMutation } from '@tanstack/react-query'
import { apiRequest } from '@/lib/api-client'
import type { ContactInput } from '@/lib/api/types'

/** The public contact form (anonymous, 3 a minute per IP). `website` is the honeypot and stays empty for people. */
export function useSubmitContact() {
  return useMutation({
    mutationFn: (input: ContactInput) =>
      apiRequest<{ status: string }>('/api/v1/contact', { method: 'POST', body: input, anonymous: true }),
  })
}
