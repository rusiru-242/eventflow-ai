using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc;

namespace EventFlow.Api.Endpoints;

/// <summary>/api/v1/auth: registration, login, refresh-token rotation, logout and password reset.</summary>
internal static class AuthEndpoints
{
    private const string InvalidCredentials = "Invalid email or password.";
    private const string AcceptedMessage =
        "If the details are valid, we have sent an e-mail. Follow the link in it to continue.";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapV1("/auth").WithTags("Auth");

        auth.MapPost("/register", async (RegisterRequest request, AuthService service, CancellationToken ct) =>
            {
                var result = await service.RegisterAsync(
                    new RegisterCommand(request.Email, request.Password, request.FirstName, request.LastName, request.TimeZone), ct);
                return result.Outcome switch
                {
                    RegisterOutcome.Accepted => TypedResults.Accepted((string?)null, new MessageResponse(AcceptedMessage)),
                    RegisterOutcome.EmailNotConfigured => Problems.Status(StatusCodes.Status503ServiceUnavailable,
                        "email-not-configured", "Registration is unavailable: e-mail delivery is not configured."),
                    _ => Problems.Validation(result.Errors!),
                };
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Register)
            .Validate<RegisterRequest>()
            .WithName("Register")
            .WithSummary("Creates an Attendee account and sends a confirmation e-mail. Always 202 for valid input (no account enumeration).")
            .Produces<MessageResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        auth.MapPost("/login", async (LoginRequest request, HttpContext http, AuthService service, CancellationToken ct) =>
            {
                var result = await service.LoginAsync(request.Email, request.Password, http.Connection.RemoteIpAddress, ct);
                return result.Outcome switch
                {
                    LoginOutcome.Succeeded => TypedResults.Ok(RefreshTokenTransport.Issue(http, result.Session!)),
                    LoginOutcome.EmailNotConfirmed => Problems.Status(StatusCodes.Status403Forbidden,
                        "email-not-confirmed", "Confirm your e-mail address before signing in."),
                    _ => Problems.Unauthorized(InvalidCredentials),
                };
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Login)
            .Validate<LoginRequest>()
            .WithName("Login")
            .WithSummary("Returns an access token. Web: the refresh token is set as an HttpOnly cookie. Mobile (X-Client: mobile): it is in the body.")
            .Produces<TokenResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        auth.MapPost("/refresh", async (
                [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RefreshRequest? request,
                HttpContext http, AuthService service, CancellationToken ct) =>
            {
                var presented = RefreshTokenTransport.Read(http.Request, request?.RefreshToken);
                var session = await service.RefreshAsync(presented, http.Connection.RemoteIpAddress, ct);
                if (session is null)
                {
                    RefreshTokenTransport.Clear(http);
                    return Problems.Unauthorized("The session has ended. Sign in again.");
                }

                return TypedResults.Ok(RefreshTokenTransport.Issue(http, session));
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Refresh)
            .WithName("Refresh")
            .WithSummary("Rotates the refresh token and returns a new access token. Reusing an old refresh token ends the whole session family.")
            .Produces<TokenResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", async (
                [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RefreshRequest? request,
                HttpContext http, AuthService service, CancellationToken ct) =>
            {
                await service.LogoutAsync(http.User.UserId(), RefreshTokenTransport.Read(http.Request, request?.RefreshToken), ct);
                RefreshTokenTransport.Clear(http);
                return TypedResults.NoContent();
            })
            .WithName("Logout")
            .WithSummary("Ends the current session (the refresh-token family of this device).")
            .Produces(StatusCodes.Status204NoContent);

        auth.MapPost("/logout-all", async (HttpContext http, AuthService service, CancellationToken ct) =>
            {
                await service.LogoutAllAsync(http.User.UserId(), ct);
                RefreshTokenTransport.Clear(http);
                return TypedResults.NoContent();
            })
            .WithName("LogoutAll")
            .WithSummary("Ends every session of the current user; existing access tokens stop working within 60 seconds.")
            .Produces(StatusCodes.Status204NoContent);

        auth.MapPost("/confirm-email", async (ConfirmEmailRequest request, AuthService service, CancellationToken ct) =>
                await service.ConfirmEmailAsync(request.UserId, request.Token, ct)
                    ? TypedResults.NoContent()
                    : Problems.Validation(FieldErrors.Of("token", "The confirmation link is invalid or has expired.")))
            .AllowAnonymous()
            .Validate<ConfirmEmailRequest>()
            .WithName("ConfirmEmail")
            .WithSummary("Confirms an e-mail address with the token from the confirmation link.")
            .Produces(StatusCodes.Status204NoContent);

        auth.MapPost("/forgot-password", async (ForgotPasswordRequest request, AuthService service, CancellationToken ct) =>
            {
                await service.ForgotPasswordAsync(request.Email, ct);
                return TypedResults.Accepted((string?)null, new MessageResponse(AcceptedMessage));
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.ForgotPassword)
            .Validate<ForgotPasswordRequest>()
            .WithName("ForgotPassword")
            .WithSummary("Sends a password-reset link if the account exists. Always 202 (no account enumeration).")
            .Produces<MessageResponse>(StatusCodes.Status202Accepted);

        auth.MapPost("/reset-password", async (ResetPasswordRequest request, AuthService service, CancellationToken ct) =>
                Problems.From(await service.ResetPasswordAsync(request.UserId, request.Token, request.NewPassword, ct)))
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.ForgotPassword)
            .Validate<ResetPasswordRequest>()
            .WithName("ResetPassword")
            .WithSummary("Sets a new password with the token from the reset link and ends every session.")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }
}
