namespace EventFlow.Infrastructure.Auth;

/// <summary>Validation-style errors: field name → messages (rendered as ProblemDetails <c>errors</c>).</summary>
public sealed class FieldErrors : Dictionary<string, string[]>
{
    public FieldErrors()
        : base(StringComparer.Ordinal)
    {
    }

    public static FieldErrors Of(string field, string message) => new() { [field] = [message] };
}

public sealed record RegisterCommand(string Email, string Password, string FirstName, string LastName, string? TimeZone);

public enum RegisterOutcome
{
    /// <summary>Accepted. Also returned when the e-mail already has an account (no user enumeration).</summary>
    Accepted,
    Invalid,
    EmailNotConfigured,
}

public sealed record RegisterResult(RegisterOutcome Outcome, FieldErrors? Errors = null);

/// <summary>A new or rotated session. The refresh token is raw here and only ever leaves through the response.</summary>
public sealed record AuthSession(
    string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

public enum LoginOutcome
{
    Succeeded,

    /// <summary>Unknown e-mail, wrong password or locked out: one generic answer.</summary>
    InvalidCredentials,

    /// <summary>Only returned after the correct password was given.</summary>
    EmailNotConfirmed,
}

public sealed record LoginResult(LoginOutcome Outcome, AuthSession? Session = null);

public sealed record MeResult(
    Guid Id, string Email, string FirstName, string LastName, string TimeZone,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

public sealed record ProfileUpdate(string FirstName, string LastName, string TimeZone);

public enum OperationOutcome
{
    Succeeded,
    NotFound,
    Invalid,
    Conflict,
}

public sealed record OperationResult(OperationOutcome Outcome, string? Message = null, FieldErrors? Errors = null)
{
    public static OperationResult Success { get; } = new(OperationOutcome.Succeeded);

    public static OperationResult NotFound(string message) => new(OperationOutcome.NotFound, message);

    public static OperationResult Conflict(string message) => new(OperationOutcome.Conflict, message);

    public static OperationResult Invalid(FieldErrors errors) => new(OperationOutcome.Invalid, "One or more fields are invalid.", errors);
}

public sealed record OperationResult<T>(OperationOutcome Outcome, T? Value = default, string? Message = null)
{
    public static OperationResult<T> Success(T value) => new(OperationOutcome.Succeeded, value);

    public static OperationResult<T> NotFound(string message) => new(OperationOutcome.NotFound, default, message);
}
