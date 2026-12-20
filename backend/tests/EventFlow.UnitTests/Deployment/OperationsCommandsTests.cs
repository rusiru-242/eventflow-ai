using EventFlow.Api.Seeding;
using FluentAssertions;

namespace EventFlow.UnitTests.Deployment;

public class OperationsCommandsTests
{
    [Theory]
    [InlineData("healthcheck", true)]
    [InlineData("create-admin", true)]
    [InlineData("seed", false)]
    [InlineData("--urls", false)]
    public void Only_the_operator_verbs_replace_the_web_host(string verb, bool invoked) =>
        OperationsCommands.IsInvoked([verb]).Should().Be(invoked);

    [Fact]
    public void Create_admin_takes_its_values_from_options_and_never_a_password()
    {
        OperationsCommands.TryParseCreateAdmin(
            ["create-admin", "--email", "a@b.c", "--first-name", "Ada", "--last-name", "L", "--password-stdin"],
            out var email, out var first, out var last, out var stdin, out var connection).Should().BeTrue();

        (email, first, last, stdin, connection).Should().Be(("a@b.c", "Ada", "L", true, "MigrationsConnection"));
    }

    [Theory]
    [InlineData("create-admin", "--email", "a@b.c")]
    [InlineData("create-admin", "--email", "a@b.c", "--first-name", "A", "--last-name", "B", "--password", "hunter2")]
    [InlineData("create-admin", "--first-name", "A", "--last-name", "B")]
    public void A_password_argument_or_a_missing_value_is_a_usage_error(params string[] args) =>
        OperationsCommands.TryParseCreateAdmin(args, out _, out _, out _, out _, out _).Should().BeFalse();
}
