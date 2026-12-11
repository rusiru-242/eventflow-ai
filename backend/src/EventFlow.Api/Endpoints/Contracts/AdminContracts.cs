using FluentValidation;

namespace EventFlow.Api.Endpoints.Contracts;

public sealed record SetUserRolesRequest(IReadOnlyList<string> Roles);

public sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);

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
    }
}
