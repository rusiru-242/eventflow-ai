using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Attendance;
using EventFlow.Infrastructure.Budgeting;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;
using EventFlow.Infrastructure.Platform;
using EventFlow.Infrastructure.Resources;
using EventFlow.Infrastructure.Tickets;
using EventFlow.Infrastructure.Venues;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure;

public static class EventsDependencyInjection
{
    /// <summary>
    /// Events, ticket types, registrations, tickets, check-in and idempotency. Needs <c>AddIdentityAndTokens</c>
    /// (for <see cref="Auth.AuditWriter"/> and the current user). The QR key is validated at startup.
    /// </summary>
    public static IServiceCollection AddEventManagement(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<QrOptions>().Bind(configuration.GetSection(QrOptions.SectionName))
            .Validate(o => QrOptions.Validate(o) is null, QrOptions.Validate(new QrOptions())!)
            .ValidateOnStart();
        services.AddOptions<CheckInOptions>().Bind(configuration.GetSection(CheckInOptions.SectionName))
            .Validate(o => o.OpensMinutesBeforeStart >= 0 && o.ClosesMinutesAfterEnd >= 0,
                "CheckIn window minutes must not be negative.")
            .ValidateOnStart();

        services.AddScoped<PlatformSettings>();
        services.AddScoped<EventAccess>();
        services.AddScoped<ReservationLedger>();
        services.AddScoped<AllocationLedger>();
        services.AddScoped<EventStatusChanger>();
        services.AddScoped<EventService>();
        services.AddScoped<EventCategoryService>();
        services.AddScoped<TicketTypeService>();
        services.AddScoped<RegistrationService>();
        services.AddSingleton<QrTicketSigner>();
        services.AddScoped<TicketQrService>();
        services.AddScoped<CheckInService>();
        services.AddScoped<IdempotencyStore>();
        return services;
    }

    /// <summary>Venues, features, blocks, availability and venue reservations (Phase 06).</summary>
    public static IServiceCollection AddVenueManagement(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<PlatformSettings>();
        services.AddScoped<VenueAccess>();
        services.AddScoped<VenueService>();
        services.AddScoped<VenueFeatureService>();
        services.AddScoped<VenueBlockService>();
        services.AddScoped<VenueAvailabilityService>();
        services.AddScoped<ReservationService>();
        services.AddOptions<VenueOptions>().Bind(configuration.GetSection(VenueOptions.SectionName))
            .Validate(o => VenueOptions.Validate(o) is null, "Venues:HoldDuration and Venues:MaxHoldDuration are invalid.")
            .ValidateOnStart();
        return services;
    }

    /// <summary>Equipment catalogue, stock, availability, allocations, movements and shortages (Phase 07).</summary>
    public static IServiceCollection AddResourceManagement(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<EquipmentStock>();
        services.AddScoped<EquipmentCategoryService>();
        services.AddScoped<EquipmentService>();
        services.AddScoped<EquipmentUnitService>();
        services.AddScoped<EquipmentAvailabilityService>();
        services.AddScoped<AllocationService>();
        services.AddScoped<MovementService>();
        services.AddScoped<ShortageService>();
        services.AddOptions<ResourceOptions>().Bind(configuration.GetSection(ResourceOptions.SectionName))
            .Validate(o => ResourceOptions.Validate(o) is null, "Resources:HoldDuration and Resources:MaxHoldDuration are invalid.")
            .ValidateOnStart();
        return services;
    }

    /// <summary>Budgets, budget rules, approval policies, the manual approval path and scheduling (Phase 08).</summary>
    public static IServiceCollection AddBudgetsAndApprovals(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<PlatformSettings>();
        services.AddScoped<BudgetService>();
        services.AddScoped<BudgetRuleService>();
        services.AddScoped<ApprovalPolicyService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<SchedulingService>();
        services.AddScoped<EventReadinessService>();
        services.AddScoped<OrganizerDashboardService>();
        services.AddScoped<AttendeeExportService>();
        services.AddScoped<EventFlow.Infrastructure.Ai.PlanningRequestService>();
        services.AddOptions<ApprovalOptions>().Bind(configuration.GetSection(ApprovalOptions.SectionName))
            .Validate(o => ApprovalOptions.Validate(o) is null, "Approvals:ReviewHoldDuration and Approvals:ReminderAfter must be at least 1 minute.")
            .ValidateOnStart();
        return services;
    }
}
