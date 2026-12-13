using EventFlow.Infrastructure.Admin;
using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record SetUserRolesRequest(IReadOnlyList<string> Roles);

public sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions, string Reason);

/// <summary>POST /users: a staff account. No password: the person confirms the e-mail, then uses "Forgot password".</summary>
public sealed record CreateUserRequest(string Email, string FirstName, string LastName, IReadOnlyList<string> Roles);

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(256).EmailAddress();
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Roles).NotNull().Must(r => r is { Count: > 0 and <= 20 }).WithMessage("Choose at least one role.");
        RuleForEach(x => x.Roles).NotEmpty().MaximumLength(256);
    }
}

public sealed record UpdateSettingsRequest(IReadOnlyList<SettingChange> Changes);

internal sealed class UpdateSettingsRequestValidator : AbstractValidator<UpdateSettingsRequest>
{
    public UpdateSettingsRequestValidator()
    {
        RuleFor(x => x.Changes).NotNull().Must(c => c is { Count: > 0 and <= 20 }).WithMessage("Send between 1 and 20 settings.");
        RuleForEach(x => x.Changes).Must(c => c is { Key.Length: > 0 }).WithMessage("Every change needs a key.");
    }
}

internal sealed class SetUserRolesRequestValidator : AbstractValidator<SetUserRolesRequest>
{
    public SetUserRolesRequestValidator()
    {
        RuleFor(x => x.Roles).NotNull().Must(r => r.Count <= 20).WithMessage("Too many roles.");
        RuleForEach(x => x.Roles).NotEmpty().MaximumLength(256);
    }
}

internal sealed class SetRolePermissionsRequestValidator : AbstractValidator<SetRolePermissionsRequest>
{
    public SetRolePermissionsRequestValidator()
    {
        RuleFor(x => x.Permissions).NotNull().Must(p => p.Count <= 200).WithMessage("Too many permissions.");
        RuleForEach(x => x.Permissions).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(3).MaximumLength(500);
    }
}
