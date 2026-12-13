import { zodResolver } from '@hookform/resolvers/zod'
import type { ColumnDef } from '@tanstack/react-table'
import { Loader2, UserPlus } from 'lucide-react'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { z } from 'zod'
import { DataTable } from '@/components/data-table'
import { FormAlert, FormField } from '@/components/form-field'
import { PageHeader } from '@/components/page-header'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { useCreateUser, useRoles, useUsers } from '@/features/admin/api'
import { RoleCheck } from '@/features/admin/role-check'
import { roleLabel } from '@/features/admin/labels'
import { PAGE_SIZE, SelectField } from '@/features/admin/ui'
import { applyApiError } from '@/features/auth/form-errors'
import type { UserSummary } from '@/lib/api/types'
import { usePageMeta } from '@/lib/seo'

const columns: ColumnDef<UserSummary>[] = [
  {
    id: 'name',
    header: 'User',
    cell: ({ row }) => (
      <div className="flex flex-col">
        <Link to={`/admin/users/${row.original.id}`} className="font-medium hover:underline">
          {row.original.firstName} {row.original.lastName}
        </Link>
        <span className="text-xs text-muted-foreground">{row.original.email}</span>
      </div>
    ),
  },
  { id: 'roles', header: 'Roles', cell: ({ row }) => row.original.roles.map(roleLabel).join(', ') || '—' },
  {
    id: 'state',
    header: 'Account',
    cell: ({ row }) =>
      row.original.isLockedOut ? 'Locked' : row.original.emailConfirmed ? 'Active' : 'E-mail not confirmed',
  },
]

/** /admin/users: every account, searched and filtered by the API. */
export function UsersPage() {
  usePageMeta({ title: 'Users' })
  const [search, setSearch] = useState('')
  const [role, setRole] = useState('')
  const [locked, setLocked] = useState('')
  const [page, setPage] = useState(1)
  const roles = useRoles()
  const users = useUsers({
    page,
    pageSize: PAGE_SIZE,
    ...(search.trim() ? { search: search.trim() } : {}),
    ...(role ? { role } : {}),
    ...(locked ? { locked: locked === 'true' } : {}),
  })

  return (
    <>
      <PageHeader
        title="Users"
        description="Accounts and their roles."
        actions={<CreateStaffDialog roles={(roles.data ?? []).map((r) => r.name)} />}
      />
      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-2">
          <Label htmlFor="user-search">Search</Label>
          <Input
            id="user-search"
            type="search"
            placeholder="Name or e-mail"
            value={search}
            onChange={(e) => {
              setSearch(e.target.value)
              setPage(1)
            }}
          />
        </div>
        <SelectField
          label="Role"
          value={role}
          onChange={(e) => {
            setRole(e.target.value)
            setPage(1)
          }}
        >
          <option value="">All roles</option>
          {roles.data?.map((r) => (
            <option key={r.id} value={r.name}>
              {roleLabel(r.name)}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Lock"
          value={locked}
          onChange={(e) => {
            setLocked(e.target.value)
            setPage(1)
          }}
        >
          <option value="">Any</option>
          <option value="true">Locked</option>
          <option value="false">Not locked</option>
        </SelectField>
      </div>
      <DataTable
        caption="Users"
        columns={columns}
        data={users.data?.items}
        isLoading={users.isPending}
        error={users.error}
        onRetry={() => void users.refetch()}
        emptyTitle="No users match"
        getRowId={(row) => row.id}
        {...(users.data
          ? {
              pagination: {
                page,
                pageSize: PAGE_SIZE,
                totalCount: users.data.totalCount,
                onPageChange: setPage,
              },
            }
          : {})}
      />
    </>
  )
}

const staffSchema = z.object({
  firstName: z.string().trim().min(1, 'Enter a first name.').max(100),
  lastName: z.string().trim().min(1, 'Enter a last name.').max(100),
  email: z.email('Enter a valid e-mail address.').max(256),
  roles: z.array(z.string()).min(1, 'Choose at least one role.'),
})
type StaffValues = z.infer<typeof staffSchema>

function CreateStaffDialog({ roles }: { roles: string[] }) {
  const [open, setOpen] = useState(false)
  const create = useCreateUser()
  const form = useForm<StaffValues>({
    resolver: zodResolver(staffSchema),
    defaultValues: { firstName: '', lastName: '', email: '', roles: [] },
  })
  const errors = form.formState.errors
  const chosen = useWatch({ control: form.control, name: 'roles' })

  const submit = form.handleSubmit(async (values) => {
    try {
      await create.mutateAsync(values)
      toast.success(`Invitation sent to ${values.email}`)
      form.reset()
      setOpen(false)
    } catch (error) {
      applyApiError(error, form.setError, ['firstName', 'lastName', 'email', 'roles'])
    }
  })

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        setOpen(next)
        if (!next) form.reset()
      }}
    >
      <DialogTrigger asChild>
        <Button>
          <UserPlus aria-hidden="true" />
          Create staff user
        </Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>Create staff user</DialogTitle>
          <DialogDescription>
            No password is set here. The person receives a confirmation e-mail, then chooses a password with “Forgot
            password”.
          </DialogDescription>
        </DialogHeader>
        <form noValidate onSubmit={(e) => void submit(e)} className="flex flex-col gap-4">
          <FormAlert message={errors.root?.message} />
          <FormField
            id="staff-first"
            label="First name"
            {...form.register('firstName')}
            error={errors.firstName?.message}
          />
          <FormField
            id="staff-last"
            label="Last name"
            {...form.register('lastName')}
            error={errors.lastName?.message}
          />
          <FormField
            id="staff-email"
            label="E-mail"
            type="email"
            {...form.register('email')}
            error={errors.email?.message}
          />
          <fieldset className="flex flex-col gap-2">
            <legend className="mb-2 text-sm font-medium">Roles</legend>
            {roles.map((role) => (
              <RoleCheck
                key={role}
                role={role}
                checked={chosen.includes(role)}
                onChange={(checked) => {
                  const current = form.getValues('roles')
                  form.setValue('roles', checked ? [...current, role] : current.filter((r) => r !== role), {
                    shouldValidate: form.formState.isSubmitted,
                  })
                }}
              />
            ))}
            {errors.roles ? <p className="text-sm text-destructive">{errors.roles.message}</p> : null}
          </fieldset>
          <DialogFooter>
            <Button type="submit" disabled={create.isPending}>
              {create.isPending ? <Loader2 className="animate-spin" aria-hidden="true" /> : null}
              Create and send e-mail
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
