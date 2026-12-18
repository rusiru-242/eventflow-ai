/**
 * Named aliases for the API's schemas. The types come from `schema.d.ts`, generated from the committed OpenAPI
 * document (`npm run gen:api`); CI fails when it is out of date, so these always match the backend.
 */
import type { components } from '@/lib/api/schema'

type Schemas = components['schemas']

export type EventStatus = Schemas['EventStatus']
export type EventVisibility = Schemas['EventVisibility']
export type EventCategory = Schemas['EventCategoryResponse']
export type EventResponse = Schemas['EventResponse']
export type EventSummary = Schemas['EventSummary']
export type EventHistoryEntry = Schemas['EventHistoryEntry']
export type EventInput = Schemas['EventInput']
export type TransitionRequest = Schemas['TransitionRequest']
export type TicketType = Schemas['TicketTypeResponse']
export type TicketTypeInput = Schemas['TicketTypeInput']
export type PublicEventSummary = Schemas['PublicEventSummary']
export type PublicEvent = Schemas['PublicEventResponse']
export type PublicTicketType = Schemas['PublicTicketType']

export type RegistrationStatus = Schemas['RegistrationStatus']
export type TicketStatus = Schemas['TicketStatus']
export type Registration = Schemas['RegistrationResponse']
export type Ticket = Schemas['TicketResponse']
export type WaitlistEntry = Schemas['WaitlistResponse']
export type Attendee = Schemas['AttendeeResponse']
export type TicketQr = Schemas['TicketQrResponse']
export type CheckInRequest = Schemas['CheckInRequest']
export type CheckInResult = Schemas['CheckInResponse']

export type EventSummaryPage = Schemas['EventSummaryPagedResponse']
export type PublicEventSummaryPage = Schemas['PublicEventSummaryPagedResponse']
export type RegistrationPage = Schemas['RegistrationResponsePagedResponse']
export type TicketPage = Schemas['TicketResponsePagedResponse']
export type WaitlistPage = Schemas['WaitlistResponsePagedResponse']
export type AttendeePage = Schemas['AttendeeResponsePagedResponse']

export type BookingStatus = Schemas['BookingStatus']
export type BusyKind = Schemas['BusyKind']
export type PricingBasis = Schemas['PricingBasis']
export type Venue = Schemas['VenueResponse']
export type VenueSummary = Schemas['VenueSummary']
export type VenueInput = Schemas['VenueInput']
export type VenueFeature = Schemas['VenueFeatureResponse']
export type VenueFeatureInput = Schemas['VenueFeatureInput']
export type VenueBlock = Schemas['VenueBlockResponse']
export type VenueBlockInput = Schemas['VenueBlockInput']
export type VenueSearchResult = Schemas['VenueSearchResult']
export type PriceEstimate = Schemas['PriceEstimate']
export type Availability = Schemas['AvailabilityResponse']
export type BusyInterval = Schemas['BusyInterval']
export type Reservation = Schemas['ReservationResponse']
export type ReservationRequest = Schemas['ReservationRequest']
export type ReservationCalendarItem = Schemas['ReservationCalendarItem']

export type VenueSummaryPage = Schemas['VenueSummaryPagedResponse']
export type VenueSearchPage = Schemas['VenueSearchResultPagedResponse']
export type ReservationCalendarPage = Schemas['ReservationCalendarItemPagedResponse']

export type EquipmentUnitStatus = Schemas['EquipmentUnitStatus']
export type MovementType = Schemas['MovementType']
export type EquipmentCategory = Schemas['EquipmentCategoryResponse']
export type EquipmentCategoryInput = Schemas['EquipmentCategoryInput']
export type Equipment = Schemas['EquipmentResponse']
export type EquipmentSummary = Schemas['EquipmentSummary']
export type EquipmentInput = Schemas['EquipmentInput']
export type EquipmentUnit = Schemas['EquipmentUnitResponse']
export type EquipmentUnitInput = Schemas['EquipmentUnitInput']
export type EquipmentUnitUpdate = Schemas['EquipmentUnitUpdate']
export type StockAdjustmentRequest = Schemas['StockAdjustmentRequest']
export type StockAdjustment = Schemas['StockAdjustmentResponse']
export type ShortageWarning = Schemas['ShortageWarning']
export type EquipmentAvailability = Schemas['EquipmentAvailabilityResponse']
export type EquipmentBusyInterval = Schemas['EquipmentBusyInterval']
export type DemandSegment = Schemas['DemandSegmentResponse']
export type BatchAvailability = Schemas['BatchAvailabilityResponse']
export type ItemAvailability = Schemas['ItemAvailability']
export type AllocationItemInput = Schemas['AllocationItemInput']
export type AllocationRequest = Schemas['AllocationRequest']
export type Allocation = Schemas['AllocationResponse']
export type AllocationSet = Schemas['AllocationSetResponse']
export type AllocationCalendarItem = Schemas['AllocationCalendarItem']
export type CostEstimate = Schemas['CostEstimate']
export type MovementRequest = Schemas['MovementRequest']
export type Movement = Schemas['MovementResponse']
export type MovementSummary = Schemas['MovementSummary']
export type MovementList = Schemas['MovementListResponse']
export type RecordedMovement = Schemas['RecordedMovementResponse']
export type ShortageReport = Schemas['ShortageReport']
export type EquipmentShortage = Schemas['EquipmentShortage']

export type EquipmentSummaryPage = Schemas['EquipmentSummaryPagedResponse']
export type AllocationCalendarPage = Schemas['AllocationCalendarItemPagedResponse']

// ---- Budgets and approvals (Phase 08) ----------------------------------------------------------------------------
export type Budget = Schemas['BudgetResponse']
export type BudgetInput = Schemas['BudgetInput']
export type BudgetItem = Schemas['BudgetItemResponse']
export type BudgetItemInput = Schemas['BudgetItemInput']
export type BudgetCategory = Schemas['BudgetCategory']
export type BudgetStatus = Schemas['BudgetStatus']
export type BudgetEvaluation = Schemas['BudgetEvaluationResponse']
export type BudgetSuggestions = Schemas['BudgetSuggestionsResponse']
export type BudgetSuggestion = Schemas['BudgetSuggestion']
export type RuleResult = Schemas['RuleResultResponse']
export type Expense = Schemas['ExpenseResponse']
export type ExpenseInput = Schemas['ExpenseInput']
export type ExpensePage = Schemas['ExpenseResponsePagedResponse']
export type BudgetRule = Schemas['BudgetRuleResponse']
export type BudgetRuleCreateInput = Schemas['BudgetRuleCreateInput']
export type BudgetRuleUpdateInput = Schemas['BudgetRuleUpdateInput']
export type ApprovalPolicy = Schemas['ApprovalPolicyResponse']
export type ApprovalPolicyInput = Schemas['ApprovalPolicyInput']
export type ApprovalSummary = Schemas['ApprovalSummary']
export type ApprovalSummaryPage = Schemas['ApprovalSummaryPagedResponse']
export type ApprovalDetail = Schemas['ApprovalDetail']
export type ApprovalRequestStatus = Schemas['ApprovalRequestStatus']
export type ApprovalDecisionType = Schemas['ApprovalDecisionType']
export type DecisionInput = Schemas['DecisionInput']
export type DecisionResult = Schemas['DecisionResult']
export type Submission = Schemas['SubmissionResponse']
export type ScheduleResult = Schemas['ScheduleResponse']

// ---- Notifications, dashboard and contact (Phase 09) --------------------------------------------------------------
export type NotificationChannel = Schemas['NotificationChannel']
export type AppNotification = Schemas['NotificationResponse']
export type NotificationPage = Schemas['NotificationResponsePagedResponse']
export type UnreadCount = Schemas['UnreadCountResponse']
export type MarkAllRead = Schemas['MarkAllReadResponse']
export type NotificationPreferences = Schemas['NotificationPreferencesResponse']
export type NotificationPreferenceItem = Schemas['NotificationPreferenceItem']
export type NotificationPreferencesInput = Schemas['NotificationPreferencesInput']
export type Dashboard = Schemas['DashboardResponse']
export type EventApproval = Schemas['EventApprovalResponse']
export type ApprovalDecision = Schemas['ApprovalDecisionResponse']
export type ContactInput = Schemas['ContactInput']

// Organizer portal (Phase 10)
export type OrganizerDashboard = Schemas['OrganizerDashboardResponse']
export type DashboardEvent = Schemas['DashboardEvent']
export type PendingAction = Schemas['PendingAction']
export type Readiness = Schemas['ReadinessResponse']
export type ReadinessItem = Schemas['ReadinessItem']
export type ReadinessAction = Schemas['ReadinessAction']

// AI API contract v1 (ADR 0004; proposal review and execution answer 501 until Phase 17)
export type EventFormat = Schemas['EventFormat']
export type PlanningRequestInput = Schemas['PlanningRequestInput']
export type PlanningRequirementsInput = Schemas['PlanningRequirementsInput']
export type PlanningRequestResult = Schemas['PlanningRequestResult']
export type EventRequest = Schemas['EventRequestResponse']
export type ProposalV1 = Schemas['ProposalV1']
// AI runs (Phase 13)
export type AiRunSummary = Schemas['AiRunSummary']
export type AiRunDetail = Schemas['AiRunDetail']
export type AiRunPage = Schemas['AiRunSummaryPagedResponse']
export type AiWorkflowStatus = Schemas['AiWorkflowStatus']
// Venue shortlist (Phase 15)
export type VenueShortlist = Schemas['VenueShortlistResponse']
export type VenueShortlistEntry = Schemas['VenueShortlistEntry']
// Equipment list (Phase 16)
export type ResourceProposal = Schemas['ResourceProposalResponse']
export type ResourceLine = Schemas['ResourceLine']
export type ResourceItem = Schemas['ResourceItem']
export type ResourceAllocationResponse = Schemas['ResourceAllocationResponse']
export type ResourceLineOutcome = Schemas['ResourceLineOutcome']
// Budget check and guided AI setup (Phase 17)
export type BudgetCheck = Schemas['BudgetCheckResponse']
export type BudgetRuleView = Schemas['BudgetRuleView']
export type BudgetFixView = Schemas['BudgetFixView']
export type BudgetFixApplyResponse = Schemas['BudgetFixApplyResponse']
export type AiWorkflow = Schemas['AiWorkflowView']
export type WorkflowStage = Schemas['WorkflowStage']
export type WorkflowStartResponse = Schemas['WorkflowStartResponse']
export type WorkflowCancelResponse = Schemas['WorkflowCancelResponse']
export type ApprovalAssistance = Schemas['ApprovalAssistance']
// Planning proposals (Phase 14)
export type PlanningSection = Schemas['PlanningSection']
export type ProposalValidationResult = Schemas['ProposalValidationResult']
export type ProposalReviewResult = Schemas['ProposalReviewResult']

/** Query parameters shared by every paged list. */
export interface PageParams {
  page?: number
  pageSize?: number
}

/** Builds a query string, leaving out empty values. */
export function toQuery(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== '') search.set(key, String(value))
  }
  const text = search.toString()
  return text ? `?${text}` : ''
}

/** The `If-Match` header for a record version (the API's ETag is the quoted version). */
export function ifMatch(version: string): Record<string, string> {
  return { 'If-Match': `"${version}"` }
}

const idempotencyKeys = new WeakMap<object, string>()

/**
 * One `Idempotency-Key` per mutation call. TanStack Query passes the same variables object to every retry of a
 * call, so retries reuse the key (and get the stored response) while a new call gets a new key.
 */
export function idempotencyKeyFor(variables: object): Record<string, string> {
  let key = idempotencyKeys.get(variables)
  if (key === undefined) {
    key = crypto.randomUUID()
    idempotencyKeys.set(variables, key)
  }
  return { 'Idempotency-Key': key }
}

// ---- Staff screens (Phase 11) -----------------------------------------------------------------------------------

export type AdminOverview = Schemas['AdminOverviewResponse']
export type SystemHealth = Schemas['SystemHealthResponse']
export type AuditLogItem = Schemas['AuditLogItem']
export type AuditLogDetail = Schemas['AuditLogDetail']
export type AuditLogPage = Schemas['AuditLogItemPagedResponse']
export type BudgetListItem = Schemas['BudgetListItem']
export type BudgetListPage = Schemas['BudgetListItemPagedResponse']
export type Setting = Schemas['SettingResponse']
export type SettingChange = Schemas['SettingChange']
export type ContactMessage = Schemas['ContactMessageResponse']
export type ContactMessagePage = Schemas['ContactMessageResponsePagedResponse']
export type EventAdminPage = Schemas['EventAdminSummaryPagedResponse']
export type EventAdminSummary = Schemas['EventAdminSummary']
export type UserSummary = Schemas['UserSummary']
export type UserPage = Schemas['UserSummaryPagedResult']
export type CreateUserInput = Schemas['CreateUserRequest']
export type RoleSummary = Schemas['RoleSummary']
export type RolePermissions = Schemas['RolePermissions']
export type PermissionInfo = Schemas['PermissionInfo']
