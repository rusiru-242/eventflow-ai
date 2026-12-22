using EventFlow.Domain.Access;
using EventFlow.Domain.Ai;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Attendance;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Events;
using EventFlow.Domain.Inventory;
using EventFlow.Domain.Platform;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence.ModelBuilding;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace EventFlow.Infrastructure.Persistence;

/// <summary>
/// The single EF Core context for EventFlow. Only the API (through Infrastructure) uses it.
/// Schema: docs/DATABASE_DESIGN.md. Objects EF cannot express (exclusion constraints, triggers,
/// GiST index) are created by the raw-SQL migration ExtensionsExclusionsTriggers.
/// </summary>
public sealed class EventFlowDbContext(DbContextOptions<EventFlowDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid, ApplicationUserClaim, ApplicationUserRole,
        ApplicationUserLogin, ApplicationRoleClaim, ApplicationUserToken>(options), Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.IDataProtectionKeyContext
{
    /// <summary>ASP.NET Data Protection key ring (e-mail confirmation and password-reset tokens): shared and kept across restarts and deploys.</summary>
    public DbSet<Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey> DataProtectionKeys => Set<Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey>();

    // Access
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();

    // Events
    public DbSet<EventCategory> EventCategories => Set<EventCategory>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventRequest> EventRequests => Set<EventRequest>();
    public DbSet<EventStatusHistory> EventStatusHistory => Set<EventStatusHistory>();

    // Attendance
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<EventRegistration> EventRegistrations => Set<EventRegistration>();
    public DbSet<WaitlistEntry> Waitlist => Set<WaitlistEntry>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<CheckIn> CheckIns => Set<CheckIn>();

    // Venues
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<VenueFeature> VenueFeatures => Set<VenueFeature>();
    public DbSet<VenueFeatureLink> VenueFeatureLinks => Set<VenueFeatureLink>();
    public DbSet<VenueBlock> VenueBlocks => Set<VenueBlock>();
    public DbSet<VenueReservation> VenueReservations => Set<VenueReservation>();

    // Inventory
    public DbSet<EquipmentCategory> EquipmentCategories => Set<EquipmentCategory>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<EquipmentUnit> EquipmentUnits => Set<EquipmentUnit>();
    public DbSet<ResourceAllocation> ResourceAllocations => Set<ResourceAllocation>();
    public DbSet<ResourceMovement> ResourceMovements => Set<ResourceMovement>();

    // Budgeting
    public DbSet<EventBudget> EventBudgets => Set<EventBudget>();
    public DbSet<BudgetItem> BudgetItems => Set<BudgetItem>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<BudgetRule> BudgetRules => Set<BudgetRule>();

    // AI
    public DbSet<AiWorkflow> AiWorkflows => Set<AiWorkflow>();
    public DbSet<AiWorkflowStep> AiWorkflowSteps => Set<AiWorkflowStep>();
    public DbSet<AiProposal> AiProposals => Set<AiProposal>();
    public DbSet<AiProposalItem> AiProposalItems => Set<AiProposalItem>();
    public DbSet<AiValidationResult> AiValidationResults => Set<AiValidationResult>();
    public DbSet<AiToolCall> AiToolCalls => Set<AiToolCall>();

    // Approvals
    public DbSet<ApprovalPolicy> ApprovalPolicies => Set<ApprovalPolicy>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalDecision> ApprovalDecisions => Set<ApprovalDecision>();

    // Platform
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();
    public DbSet<FileAttachment> FileAttachments => Set<FileAttachment>();

    /// <summary>
    /// Pin the Identity schema to Version2 (no passkeys table). The approved design has exactly 52 tables;
    /// passkey support (Identity schema Version3) would be a Phase 03 decision with its own migration.
    /// </summary>
    protected override Version SchemaVersion => IdentitySchemaVersions.Version2;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Every FK index is declared explicitly in the configurations (design: index every FK, except
        // created_by/updated_by per decision Q5). A unit test checks that no FK is left uncovered.
        configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();

        // Money default: numeric(14,2). Budget quantities override this with numeric(12,2).
        configurationBuilder.Properties<decimal>().HavePrecision(14, 2);

        // Half-open time windows are stored as tstzrange (ModelConventions adds the bounded-range CHECK).
        configurationBuilder.Properties<Domain.Common.TimeWindow>().HaveConversion<TimeWindowConverter>().HaveColumnType("tstzrange");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Schema Version2: the base class still exposes a UserPasskeys DbSet, so exclude passkey types explicitly.
        builder.Ignore<IdentityUserPasskey<Guid>>();
        builder.Ignore<IdentityPasskeyData>();

        // Rename the Identity tables before any configuration adds FKs to them, so generated
        // constraint names use the final table names (e.g. fk_events_users_organizer_id).
        builder.Entity<ApplicationUser>().ToTable("users");
        builder.Entity<ApplicationRole>().ToTable("roles");
        builder.Entity<ApplicationUserRole>().ToTable("user_roles");
        builder.Entity<ApplicationUserClaim>().ToTable("user_claims");
        builder.Entity<ApplicationUserLogin>().ToTable("user_logins");
        builder.Entity<ApplicationUserToken>().ToTable("user_tokens");
        builder.Entity<ApplicationRoleClaim>().ToTable("role_claims");

        builder.ApplyConfigurationsFromAssembly(typeof(EventFlowDbContext).Assembly);
        ModelConventions.Apply(builder);
    }
}
