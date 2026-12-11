using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Endpoints;

/// <summary>/api/v1/me: the signed-in user's own account. Any authenticated user; no permission needed.</summary>
internal static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapV1("/me").WithTags("Me");

        me.MapGet("/", async (HttpContext http, AuthService service, CancellationToken ct) =>
                await service.GetMeAsync(http.User.UserId(), ct) is { } user
                    ? TypedResults.Ok(new MeResponse(user.Id, user.Email, user.FirstName, user.LastName, user.TimeZone,
                        user.Roles, user.Permissions))
                    : Problems.NotFound("The user does not exist."))
            .WithName("GetMe")
            .WithSummary("The current user's id, e-mail, names, roles and permissions (read from the database).")
            .Produces<MeResponse>();

        me.MapPut("/profile", async (UpdateProfileRequest request, HttpContext http, AuthService service, CancellationToken ct) =>
                await service.UpdateProfileAsync(http.User.UserId(),
                    new ProfileUpdate(request.FirstName, request.LastName, request.TimeZone), ct)
                    ? TypedResults.NoContent()
                    : Problems.NotFound("The user does not exist."))
            .Validate<UpdateProfileRequest>()
            .WithName("UpdateMyProfile")
            .WithSummary("Updates the current user's first name, last name and time zone.")
            .Produces(StatusCodes.Status204NoContent);

        me.MapPost("/change-password", async (ChangePasswordRequest request, HttpContext http, AuthService service, CancellationToken ct) =>
            {
                var result = await service.ChangePasswordAsync(http.User.UserId(), request.CurrentPassword, request.NewPassword, ct);
                if (result.Outcome == OperationOutcome.Succeeded)
                {
                    RefreshTokenTransport.Clear(http);
                }

                return Problems.From(result);
            })
            .Validate<ChangePasswordRequest>()
            .WithName("ChangeMyPassword")
            .WithSummary("Changes the password and ends every session; sign in again afterwards.")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }
}
