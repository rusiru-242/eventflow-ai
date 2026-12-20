import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiDownload, apiRequest, apiRequestWithHeaders } from '@/lib/api-client'
import {
  toQuery,
  type AdminOverview,
  type AuditLogDetail,
  type AuditLogPage,
  type BudgetListPage,
  type ContactMessage,
  type ContactMessagePage,
  type CreateUserInput,
  type EventAdminPage,
  type EventStatus,
  type PageParams,
  type PermissionInfo,
  type RolePermissions,
  type RoleSummary,
  type Setting,
  type SettingChange,
  type SystemHealth,
  type UserPage,
  type UserSummary,
} from '@/lib/api/types'

const API = '/api/v1'

export const adminKeys = {
  overview: ['admin', 'overview'] as const,
  health: ['admin', 'system-health'] as const,
  usersAll: ['admin', 'users'] as const,
  users: (params: UsersParams) => ['admin', 'users', 'list', params] as const,
  user: (id: string) => ['admin', 'users', 'detail', id] as const,
  roles: ['admin', 'roles'] as const,
  rolePermissions: (id: string) => ['admin', 'role-permissions', id] as const,
  permissions: ['admin', 'permissions'] as const,
  settings: ['admin', 'settings'] as const,
  auditAll: ['admin', 'audit'] as const,
  audit: (params: AuditParams) => ['admin', 'audit', 'list', params] as const,
  auditEntry: (id: string) => ['admin', 'audit', 'detail', id] as const,
  budgets: (params: BudgetListParams) => ['budgets', 'admin-list', params] as const,
  events: (params: AllEventsParams) => ['admin', 'events', params] as const,
  contactAll: ['admin', 'contact-messages'] as const,
  contact: (params: ContactParams) => ['admin', 'contact-messages', params] as const,
}

export interface UsersParams extends PageParams {
  search?: string
  role?: string
  locked?: boolean
}

export interface AuditParams extends PageParams {
  actorId?: string
  actorType?: string
  action?: string
  entityType?: string
  entityId?: string
  from?: string
  to?: string
  sort?: string
}

export interface BudgetListParams extends PageParams {
  status?: string
  overLimit?: boolean
  hasBlockingFailures?: boolean
  q?: string
}

export interface AllEventsParams extends PageParams {
  q?: string
  status?: EventStatus
  category?: string
  organizerId?: string
  from?: string
  to?: string
  sort?: string
}

export interface ContactParams extends PageParams {
  handled?: boolean
}

export function useOverview() {
  return useQuery({
    queryKey: adminKeys.overview,
    queryFn: ({ signal }) => apiRequest<AdminOverview>(`${API}/admin/overview`, { signal }),
  })
}

export function useSystemHealth(enabled: boolean) {
  return useQuery({
    queryKey: adminKeys.health,
    queryFn: ({ signal }) => apiRequest<SystemHealth>(`${API}/admin/system-health`, { signal }),
    enabled,
    refetchInterval: 60_000,
  })
}

// ---- Users and roles ---------------------------------------------------------------------------------------------

export function useUsers(params: UsersParams, enabled = true) {
  return useQuery({
    queryKey: adminKeys.users(params),
    queryFn: ({ signal }) => apiRequest<UserPage>(`${API}/users${toQuery({ ...params })}`, { signal }),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useUser(id: string) {
  return useQuery({
    queryKey: adminKeys.user(id),
    queryFn: ({ signal }) => apiRequest<UserSummary>(`${API}/users/${id}`, { signal }),
  })
}

export function useRoles() {
  return useQuery({
    queryKey: adminKeys.roles,
    queryFn: ({ signal }) => apiRequest<RoleSummary[]>(`${API}/roles`, { signal }),
  })
}

export function usePermissionCatalog() {
  return useQuery({
    queryKey: adminKeys.permissions,
    queryFn: ({ signal }) => apiRequest<PermissionInfo[]>(`${API}/permissions`, { signal }),
    staleTime: 10 * 60_000,
  })
}

export function useRolePermissions(roles: readonly RoleSummary[] | undefined) {
  return useQuery({
    queryKey: adminKeys.rolePermissions((roles ?? []).map((r) => r.id).join(',')),
    queryFn: ({ signal }) =>
      Promise.all(
        (roles ?? []).map((role) => apiRequest<RolePermissions>(`${API}/roles/${role.id}/permissions`, { signal })),
      ),
    enabled: Boolean(roles?.length),
  })
}

function useInvalidating<TVariables, TResult>(
  mutationFn: (variables: TVariables) => Promise<TResult>,
  keys: readonly (readonly unknown[])[],
) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn,
    onSuccess: () => Promise.all(keys.map((queryKey) => queryClient.invalidateQueries({ queryKey }))),
  })
}

export function useCreateUser() {
  return useInvalidating(
    (input: CreateUserInput) => apiRequest<UserSummary>(`${API}/users`, { method: 'POST', body: input }),
    [adminKeys.usersAll, adminKeys.roles, adminKeys.auditAll, adminKeys.overview],
  )
}

export function useSetUserRoles() {
  return useInvalidating(
    ({ id, roles }: { id: string; roles: string[] }) =>
      apiRequest<undefined>(`${API}/users/${id}/roles`, { method: 'PUT', body: { roles } }),
    [adminKeys.usersAll, adminKeys.roles, adminKeys.auditAll],
  )
}

export function useSetUserLock() {
  return useInvalidating(
    ({ id, locked }: { id: string; locked: boolean }) =>
      apiRequest<undefined>(`${API}/users/${id}/${locked ? 'lock' : 'unlock'}`, { method: 'POST' }),
    [adminKeys.usersAll, adminKeys.auditAll],
  )
}

export function useSetRolePermissions() {
  return useInvalidating(
    ({ id, permissions, reason }: { id: string; permissions: string[]; reason: string }) =>
      apiRequest<undefined>(`${API}/roles/${id}/permissions`, { method: 'PUT', body: { permissions, reason } }),
    [['admin', 'role-permissions'], adminKeys.roles, adminKeys.auditAll],
  )
}

// ---- Settings, audit, budgets, events, contact messages --------------------------------------------------------

/** The settings page with its version (the ETag of the read): a save must send it back. */
export interface SettingsPage {
  settings: Setting[]
  etag: string
}

export function useSettings() {
  return useQuery({
    queryKey: adminKeys.settings,
    queryFn: async ({ signal }): Promise<SettingsPage> => {
      const { data, headers } = await apiRequestWithHeaders<Setting[]>(`${API}/settings`, { signal })
      return { settings: data, etag: headers.get('ETag') ?? '' }
    },
  })
}

/** A save made from a page that someone else has changed since fails with 412 (`precondition-failed`). */
export function useSaveSettings() {
  return useInvalidating(
    ({ changes, etag }: { changes: SettingChange[]; etag: string }) =>
      apiRequest<Setting[]>(`${API}/settings`, { method: 'PUT', body: { changes }, headers: { 'If-Match': etag } }),
    [adminKeys.settings, adminKeys.auditAll],
  )
}

export function useAuditLogs(params: AuditParams, enabled = true) {
  return useQuery({
    queryKey: adminKeys.audit(params),
    queryFn: ({ signal }) => apiRequest<AuditLogPage>(`${API}/audit-logs${toQuery({ ...params })}`, { signal }),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useAuditEntry(id: string | null) {
  return useQuery({
    queryKey: adminKeys.auditEntry(id ?? ''),
    queryFn: ({ signal }) => apiRequest<AuditLogDetail>(`${API}/audit-logs/${id ?? ''}`, { signal }),
    enabled: Boolean(id),
  })
}

/** Downloads the filtered audit log as CSV. The API needs `from` and `to`, limits the range and audits the export. */
export async function downloadAuditLog(params: AuditParams): Promise<string> {
  const file = await apiDownload(`${API}/audit-logs/export${toQuery({ ...params, page: null, pageSize: null })}`, {
    headers: { Accept: 'text/csv, application/problem+json' },
  })
  const name = file.fileName ?? 'audit-log.csv'
  const url = URL.createObjectURL(file.blob)
  try {
    const link = document.createElement('a')
    link.href = url
    link.download = name
    document.body.append(link)
    link.click()
    link.remove()
  } finally {
    URL.revokeObjectURL(url)
  }
  return name
}

export function useBudgetList(params: BudgetListParams) {
  return useQuery({
    queryKey: adminKeys.budgets(params),
    queryFn: ({ signal }) => apiRequest<BudgetListPage>(`${API}/budgets${toQuery({ ...params })}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useAllEvents(params: AllEventsParams) {
  return useQuery({
    queryKey: adminKeys.events(params),
    queryFn: ({ signal }) => apiRequest<EventAdminPage>(`${API}/events${toQuery({ ...params })}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useContactMessages(params: ContactParams) {
  return useQuery({
    queryKey: adminKeys.contact(params),
    queryFn: ({ signal }) =>
      apiRequest<ContactMessagePage>(`${API}/contact-messages${toQuery({ ...params })}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

export function useHandleContactMessage() {
  return useInvalidating(
    ({ id }: { id: string }) => apiRequest<ContactMessage>(`${API}/contact-messages/${id}/handle`, { method: 'POST' }),
    [adminKeys.contactAll, adminKeys.auditAll],
  )
}
