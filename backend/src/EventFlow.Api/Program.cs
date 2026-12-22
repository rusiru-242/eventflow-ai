using Asp.Versioning;
using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints;
using EventFlow.Api.Notifications;
using EventFlow.Api.Seeding;
using EventFlow.Application;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Admin;
using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Email;
using EventFlow.Infrastructure.Jobs;
using EventFlow.Infrastructure.Notifications;
using EventFlow.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.OpenApi;
using Serilog;
using Serilog.Formatting.Compact;

// `seed` runs the database seeders and exits without starting the web host.
if (SeedCommand.IsInvoked(args))
{
    return await SeedCommand.RunAsync(args);
}

if (OperationsCommands.IsInvoked(args))
{
    return await OperationsCommands.RunAsync(args);
}

var builder = WebApplication.CreateBuilder(args);

// Platforms hand the listening port over as PORT (Render, Railway, Fly): listen on it unless the URLs are set explicitly.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) && int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var platformPort) && platformPort is > 0 and < 65536)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{platformPort}");
}

// Production refuses to start on an unsafe or incomplete configuration (names of the wrong settings, never values).
ProductionConfiguration.ThrowIfUnsafe(builder.Configuration, builder.Environment);
// Production: refuse to start without a current schema (migrations are never applied by the API). First hosted service, so it runs before the jobs.
if (builder.Configuration.GetValue("Startup:RequireCurrentSchema", builder.Environment.IsProduction()))
{
    builder.Services.AddHostedService<SchemaStartupCheck>();
}

builder.Services.AddOptions<RefreshCookieOptions>().Bind(builder.Configuration.GetSection(RefreshCookieOptions.SectionName))
    .Validate(o => o.Validate() is null, "Auth:RefreshCookie is invalid.").ValidateOnStart();

// Every request body in this API is small JSON: refuse anything over 1 MiB before it is read (413), and bound the headers.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1024 * 1024;
    kestrel.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
});

// Logging: human-readable console in Development, structured JSON everywhere else. Each host owns its logger
// (preserveStaticLogger): nothing uses the static Log.Logger, and several hosts in one process (integration tests)
// must not write through, or dispose, each other's logger.
builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext();

    if (builder.Environment.IsDevelopment())
    {
        logger.WriteTo.Console();
    }
    else
    {
        logger.WriteTo.Console(new RenderedCompactJsonFormatter());
    }
}, preserveStaticLogger: true);

// The HTTP user is the current user (registered before AddInfrastructure, which only adds a fallback).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserAccessor, HttpCurrentUserAccessor>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddEmailDelivery(builder.Configuration, builder.Environment.IsDevelopment()); // before Identity and Notifications: their defaults only apply when nothing is registered
builder.Services.AddIdentityAndTokens(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddConfiguredAuthentication(builder.Configuration); // fails fast without valid Jwt settings
builder.Services.AddEventManagement(builder.Configuration);          // fails at startup without a valid Qr:SigningKey
builder.Services.AddVenueManagement(builder.Configuration);
builder.Services.AddResourceManagement(builder.Configuration);
builder.Services.AddBudgetsAndApprovals(builder.Configuration);
builder.Services.AddNotifications(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddSingleton<INotificationPublisher, SignalRNotificationPublisher>();
builder.Services.AddSignalR(options =>
    {
        // Server → client only: clients never send hub messages, so a tiny receive limit is enough.
        options.MaximumReceiveMessageSize = 4 * 1024;
        options.EnableDetailedErrors = false;
    })
    .AddJsonProtocol(options => JsonConfiguration.Apply(options.PayloadSerializerOptions));
builder.Services.AddAiServices(builder.Configuration);               // AI runs, dispatch and service callbacks
builder.Services.AddAdministration(builder.Configuration);           // staff screens (overview, audit, settings)
builder.Services.AddBackgroundJobs(builder.Configuration);           // recurring jobs (Jobs:<Name>:Enabled)
builder.Services.AddConfiguredJson();
builder.Services.AddValidatorsFromAssemblyContaining<Program>(includeInternalTypes: true);
builder.Services.AddConfiguredForwardedHeaders(builder.Configuration);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddConfiguredCors(builder.Configuration);
builder.Services.AddConfiguredRateLimiting(builder.Configuration);
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>(DatabaseHealthCheck.Name, tags: [DatabaseHealthCheck.Tag])
    .AddCheck<OutboxHealth>(OutboxHealth.Name)
    .AddCheck<EventFlow.Infrastructure.Email.EmailHealthCheck>(EventFlow.Infrastructure.Email.EmailHealthCheck.Name);

// Migrations are never applied at startup, in any environment: see docs/NEON_SETUP.md.

builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "EventFlow AI API",
        Version = "v1",
        Description = "EventFlow AI backend API. Send the access token as `Authorization: Bearer <token>`.",
    });
    options.OperationFilter<RequiredHeadersOperationFilter>();
    // Non-nullable C# properties are required and non-null in the schema, so generated client types are exact.
    options.SupportNonNullableReferenceTypes();
    options.NonNullableReferenceTypesAsRequired();
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Access token from POST /api/v1/auth/login or /auth/refresh.",
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
    });
});

// HSTS (outside Development; only sent on HTTPS requests, as seen through the trusted forwarded headers).
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

var app = builder.Build();

// First, so the client IP and scheme are right for everything below (only trusted proxies are honoured).
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Optional: redirect http to https when TLS ends at the API itself (never behind a platform proxy that already redirects: its health checks use plain http).
if (app.Configuration.GetValue<bool>("Https:RedirectEnabled"))
{
    app.UseHttpsRedirection();
}

app.UseSecurityHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

// PostgreSQL text cannot hold a NUL character: one in the path or query would surface as a database error (500). Refuse it up front.
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value?.Contains('\0', StringComparison.Ordinal) == true
        || context.Request.Query.Any(q => q.Key.Contains('\0', StringComparison.Ordinal) || q.Value.Any(v => v?.Contains('\0', StringComparison.Ordinal) == true)))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(
            new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = 400, Title = "The request contains a character that is not allowed.", Type = "urn:eventflow:problems:validation" });
        return;
    }

    await next();
});
app.UseSerilogRequestLogging();

var swaggerEnabled = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/swagger/v1/swagger.json", "EventFlow AI API v1"));
}

app.UseCors(CorsConfiguration.PolicyName);
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapSystemEndpoints();
app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapAdminEndpoints();
app.MapEventEndpoints();
app.MapAttendanceEndpoints();
app.MapVenueEndpoints();
app.MapReservationEndpoints();
app.MapResourceEndpoints();
app.MapBudgetEndpoints();
app.MapApprovalEndpoints();
app.MapNotificationEndpoints();
app.MapOrganizerEndpoints();
app.MapAiEndpoints();
app.MapAiRunEndpoints();
app.MapStaffEndpoints();
app.MapHub<NotificationsHub>(NotificationsHub.Path, options =>
    {
        // Long polling would put the token in many request URLs; WebSockets and SSE need one connection each.
        options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets |
                             Microsoft.AspNetCore.Http.Connections.HttpTransportType.ServerSentEvents;
    })
    .RequireAuthorization()
    .RequireRateLimiting(RateLimitPolicies.NotificationsHub);

await app.RunAsync();
return 0;
