using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Endpoints;

/// <summary>/api/v1/users, /roles and /permissions: administration (users.manage / roles.manage).</summary>
internal static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapV1("/users").WithTags("Admin: users").RequireAuthorization(Permissions.Users.Manage);

        users.MapGet("/", async (int? page, int? pageSize, string? search, string? role, bool? locked, UserAdministrationService service,
                CancellationToken ct) =>
            {
                var p = page ?? 1;
                var size = pageSize ?? 20;
                if (p < 1 || size is < 1 or > 100 || search?.Length > 256)
                {
                    return Problems.Validation(FieldErrors.Of("query", "page must be 1 or more, pageSize 1 to 100, search at most 256 characters."));
                }

                return TypedResults.Ok(await service.ListUsersAsync(p, size, search, role, locked, ct));
            })
            .WithName("ListUsers")
            .WithSummary("Lists users (paged; search matches e-mail, first or last name; role=Name; locked=true|false).")
            .Produces<PagedResult<UserSummary>>();

        users.MapPost("/", async (CreateUserRequest request, HttpContext http, UserAdministrationService service, CancellationToken ct) =>
            {
                var user = await service.CreateStaffAsync(http.User.UserId(), request.Email, request.FirstName, request.LastName,
                    request.Roles, ct);
                return TypedResults.Created($"/api/v1/users/{user.Id}", user);
            })
            .Validate<CreateUserRequest>()
            .WithName("CreateUser")
            .WithSummary("Creates a staff account without a password and e-mails the confirmation link; the person then sets a password with forgot-password. 409 email-taken; 503 email-not-configured. Audited.")
            .Produces<UserSummary>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        users.MapGet("/{id:guid}", async (Guid id, UserAdministrationService service, CancellationToken ct) =>
                await service.GetUserAsync(id, ct) is { } user ? TypedResults.Ok(user) : Problems.NotFound("The user does not exist."))
            .WithName("GetUser")
            .Produces<UserSummary>();

        users.MapPut("/{id:guid}/roles", async (Guid id, SetUserRolesRequest request, HttpContext http,
                UserAdministrationService service, CancellationToken ct) =>
                Problems.From(await service.SetRolesAsync(http.User.UserId(), id, request.Roles, ct)))
            .Validate<SetUserRolesRequest>()
            .WithName("SetUserRoles")
            .WithSummary("Replaces the user's roles. Ends the user's sessions. 409 if it would remove your own or the last administrator.")
            .Produces(StatusCodes.Status204NoContent);

        users.MapPost("/{id:guid}/lock", async (Guid id, HttpContext http, UserAdministrationService service, CancellationToken ct) =>
                Problems.From(await service.LockAsync(http.User.UserId(), id, ct)))
            .WithName("LockUser")
            .WithSummary("Locks the user out indefinitely and ends their sessions. 409 for yourself or the last administrator.")
            .Produces(StatusCodes.Status204NoContent);

        users.MapPost("/{id:guid}/unlock", async (Guid id, HttpContext http, UserAdministrationService service, CancellationToken ct) =>
                Problems.From(await service.UnlockAsync(http.User.UserId(), id, ct)))
            .WithName("UnlockUser")
            .Produces(StatusCodes.Status204NoContent);

        var roles = app.MapV1("/roles").WithTags("Admin: roles").RequireAuthorization(Permissions.Roles.Manage);

        roles.MapGet("/", async (UserAdministrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListRolesAsync(ct)))
            .WithName("ListRoles")
            .Produces<IReadOnlyList<RoleSummary>>();

        roles.MapGet("/{id:guid}/permissions", async (Guid id, UserAdministrationService service, CancellationToken ct) =>
                await service.GetRolePermissionsAsync(id, ct) is { } result
                    ? TypedResults.Ok(result)
                    : Problems.NotFound("The role does not exist."))
            .WithName("GetRolePermissions")
            .Produces<RolePermissions>();

        roles.MapPut("/{id:guid}/permissions", async (Guid id, SetRolePermissionsRequest request, HttpContext http,
                UserAdministrationService service, CancellationToken ct) =>
                Problems.From(await service.SetRolePermissionsAsync(http.User.UserId(), id, request.Permissions, request.Reason, ct)))
            .Validate<SetRolePermissionsRequest>()
            .WithName("SetRolePermissions")
            .WithSummary("Replaces the role's permissions; a reason is required and audited. SystemAdministrator cannot lose any (409). Members get the new set at their next refresh.")
            .Produces(StatusCodes.Status204NoContent);

        app.MapV1("/permissions").WithTags("Admin: roles").RequireAuthorization(Permissions.Roles.Manage)
            .MapGet("/", async (UserAdministrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListPermissionsAsync(ct)))
            .WithName("ListPermissions")
            .Produces<IReadOnlyList<PermissionInfo>>();

        return app;
    }
}
