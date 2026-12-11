using EventFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace EventFlow.Infrastructure.Auth;

/// <summary>Password policy: at least 10 characters and at least 3 of the 4 character classes.</summary>
public sealed class PasswordPolicyValidator : IPasswordValidator<ApplicationUser>
{
    public const int MinimumLength = 10;
    public const int RequiredClasses = 3;

    public const string ClassesErrorCode = "PasswordRequiresThreeClasses";

    public static int CountClasses(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var lower = password.Any(char.IsLower);
        var upper = password.Any(char.IsUpper);
        var digit = password.Any(char.IsDigit);
        var other = password.Any(c => !char.IsLetterOrDigit(c));
        return (lower ? 1 : 0) + (upper ? 1 : 0) + (digit ? 1 : 0) + (other ? 1 : 0);
    }

    public static bool IsAcceptable(string? password) =>
        password is not null && password.Length >= MinimumLength && CountClasses(password) >= RequiredClasses;

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (password is not null && password.Length >= MinimumLength && CountClasses(password) < RequiredClasses)
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = ClassesErrorCode,
                Description = "Passwords must use at least 3 of: lowercase letters, uppercase letters, digits, symbols.",
            }));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}
