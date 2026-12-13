using EventFlow.Infrastructure.Auth;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record RegisterRequest(string Email, string Password, string FirstName, string LastName, string? TimeZone);

public sealed record LoginRequest(string Email, string Password);

/// <summary>Mobile clients send the refresh token here; web clients send nothing (the cookie is used).</summary>
public sealed record RefreshRequest(string? RefreshToken);

public sealed record ConfirmEmailRequest(Guid UserId, string Token);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

public sealed record UpdateProfileRequest(string FirstName, string LastName, string TimeZone);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record MessageResponse(string Message);

public sealed record MeResponse(
    Guid Id, string Email, string FirstName, string LastName, string TimeZone,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

internal static class Rules
{
    public const int MaxEmail = 256;
    public const int MaxPassword = 128; // bounds the hashing cost per request
    public const int MaxName = 100;
    public const int MaxTimeZone = 64;
    public const int MaxToken = 2048;

    public const string PasswordPolicyMessage =
        "Use at least 10 characters and at least 3 of: lowercase letters, uppercase letters, digits, symbols.";

    public static bool IsTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out _);

    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(MaxEmail).EmailAddress();

    public static IRuleBuilderOptions<T, string> NewPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(MaxPassword)
            .Must(PasswordPolicyValidator.IsAcceptable).WithMessage(PasswordPolicyMessage);

    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(MaxName);
}

internal sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).NewPassword();
        RuleFor(x => x.FirstName).PersonName();
        RuleFor(x => x.LastName).PersonName();
        RuleFor(x => x.TimeZone).MaximumLength(Rules.MaxTimeZone)
            .Must(Rules.IsTimeZone).When(x => !string.IsNullOrWhiteSpace(x.TimeZone))
            .WithMessage("Use an IANA time zone, for example Asia/Colombo.");
    }
}

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(Rules.MaxEmail);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(Rules.MaxPassword);
    }
}

internal sealed class ConfirmEmailRequestValidator : AbstractValidator<ConfirmEmailRequest>
{
    public ConfirmEmailRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Token).NotEmpty().MaximumLength(Rules.MaxToken);
    }
}

internal sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(x => x.Email).ValidEmail();
}

internal sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Token).NotEmpty().MaximumLength(Rules.MaxToken);
        RuleFor(x => x.NewPassword).NewPassword();
    }
}

internal sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.FirstName).PersonName();
        RuleFor(x => x.LastName).PersonName();
        RuleFor(x => x.TimeZone).NotEmpty().MaximumLength(Rules.MaxTimeZone)
            .Must(Rules.IsTimeZone).WithMessage("Use an IANA time zone, for example Asia/Colombo.");
    }
}

internal sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(Rules.MaxPassword);
        RuleFor(x => x.NewPassword).NewPassword()
            .NotEqual(x => x.CurrentPassword).WithMessage("The new password must differ from the current one.");
    }
}

public sealed record RegisterDeviceRequest(string Platform, string Token);

internal sealed class RegisterDeviceRequestValidator : AbstractValidator<RegisterDeviceRequest>
{
    public RegisterDeviceRequestValidator()
    {
        RuleFor(x => x.Platform).Must(p => p is not null &&
                (p.Equals("android", StringComparison.OrdinalIgnoreCase) || p.Equals("ios", StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Use android or ios.");
        // Provider tokens are printable ASCII without spaces; the message never repeats the value.
        RuleFor(x => x.Token).NotEmpty().MaximumLength(512)
            .Must(t => t is not null && t.All(ch => ch is > ' ' and <= '~')).WithMessage("The token is not valid.");
    }
}
