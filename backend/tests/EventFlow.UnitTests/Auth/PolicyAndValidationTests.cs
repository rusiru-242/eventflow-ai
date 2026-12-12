using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Auth;
using FluentAssertions;
using FluentValidation;

namespace EventFlow.UnitTests.Auth;

public class PolicyAndValidationTests
{
    [Theory]
    [InlineData("Abcdefghij", false)]      // 2 classes
    [InlineData("abcdefgh12", false)]      // 2 classes
    [InlineData("Abcdefgh12", true)]       // 3 classes
    [InlineData("abcdefgh1!", true)]       // 3 classes
    [InlineData("Abcdef1!", false)]        // too short
    [InlineData("ABCDEFGH1!", true)]
    [InlineData("Ünïcödé-pässwörd", true)] // lower, upper, symbol
    [InlineData(null, false)]
    public void Password_policy_needs_10_characters_and_3_of_4_classes(string? password, bool acceptable) =>
        PasswordPolicyValidator.IsAcceptable(password).Should().Be(acceptable);

    private static void ShouldFailOn<T>(AbstractValidator<T> validator, T request, string property)
    {
        var result = validator.Validate(request);
        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain(property);
    }

    [Fact]
    public void Register_validator_checks_email_password_names_and_time_zone()
    {
        var validator = new RegisterRequestValidator();
        validator.Validate(new RegisterRequest("ada@example.test", "Good-Pass-123", "Ada", "Lovelace", "Asia/Colombo")).IsValid.Should().BeTrue();
        validator.Validate(new RegisterRequest("ada@example.test", "Good-Pass-123", "Ada", "Lovelace", null)).IsValid.Should().BeTrue();

        ShouldFailOn(validator, new RegisterRequest("not-an-email", "Good-Pass-123", "Ada", "L", null), "Email");
        ShouldFailOn(validator, new RegisterRequest("ada@example.test", "weakpassword", "Ada", "L", null), "Password");
        ShouldFailOn(validator, new RegisterRequest("ada@example.test", new string('a', 100) + "A1!" + new string('b', 30), "Ada", "L", null), "Password");
        ShouldFailOn(validator, new RegisterRequest("ada@example.test", "Good-Pass-123", "", "L", null), "FirstName");
        ShouldFailOn(validator, new RegisterRequest("ada@example.test", "Good-Pass-123", "Ada", new string('x', 101), null), "LastName");
        ShouldFailOn(validator, new RegisterRequest("ada@example.test", "Good-Pass-123", "Ada", "L", "Mars/Olympus"), "TimeZone");
    }

    [Fact]
    public void Other_auth_validators_reject_bad_input()
    {
        ShouldFailOn(new LoginRequestValidator(), new LoginRequest("", "x"), "Email");
        ShouldFailOn(new LoginRequestValidator(), new LoginRequest("a@b.c", new string('x', 129)), "Password");
        ShouldFailOn(new ConfirmEmailRequestValidator(), new ConfirmEmailRequest(Guid.Empty, "t"), "UserId");
        ShouldFailOn(new ForgotPasswordRequestValidator(), new ForgotPasswordRequest("nope"), "Email");
        ShouldFailOn(new ResetPasswordRequestValidator(), new ResetPasswordRequest(Guid.NewGuid(), "t", "weak"), "NewPassword");
        ShouldFailOn(new ChangePasswordRequestValidator(), new ChangePasswordRequest("Same-Pass-123", "Same-Pass-123"), "NewPassword");
        ShouldFailOn(new UpdateProfileRequestValidator(), new UpdateProfileRequest("A", "B", "UTC+5"), "TimeZone");
        ShouldFailOn(new SetUserRolesRequestValidator(), new SetUserRolesRequest([""]), "Roles[0]");
        new UpdateProfileRequestValidator().Validate(new UpdateProfileRequest("A", "B", "UTC")).IsValid.Should().BeTrue();
    }

    private sealed class FakeUser(Guid? id, params string[] permissions) : ICurrentUserAccessor
    {
        public Guid? UserId => id;

        public bool HasPermission(string permission) => permissions.Contains(permission);

        public bool IsInRole(string role) => false;
    }

    [Fact]
    public void Resource_authorizer_combines_own_and_any_permissions()
    {
        var me = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();
        var organizer = new ResourceAuthorizer(new FakeUser(me, Permissions.Events.UpdateOwn));
        var admin = new ResourceAuthorizer(new FakeUser(someoneElse, Permissions.Events.UpdateAny));
        var attendee = new ResourceAuthorizer(new FakeUser(me));
        var anonymous = new ResourceAuthorizer(new FakeUser(null, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny));

        organizer.CanAccess(me, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny).Should().BeTrue();
        organizer.CanAccess(someoneElse, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny).Should().BeFalse();
        organizer.CanAccess(null, Permissions.Events.UpdateOwn).Should().BeFalse();
        admin.CanAccess(me, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny).Should().BeTrue();
        admin.CanAccess(me, Permissions.Events.UpdateOwn).Should().BeFalse();
        attendee.CanAccess(me, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny).Should().BeFalse();
        anonymous.CanAccess(null, Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny).Should().BeFalse();
    }
}
