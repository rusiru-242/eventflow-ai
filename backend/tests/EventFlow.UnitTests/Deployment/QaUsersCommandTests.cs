using EventFlow.Api.Seeding;
using FluentAssertions;

namespace EventFlow.UnitTests.Deployment;

public class QaUsersCommandTests
{
    [Theory]
    [InlineData("qa-users", "create", "--confirm-host", "db.example.org")]
    [InlineData("qa-users", "disable", "--confirm-host", "db.example.org", "--file", "x.json")]
    public void The_verbs_parse_with_the_confirmed_host(params string[] args) =>
        QaUsersCommand.TryParse(args, out _, out var host, out _, out _, out _).Should().BeTrue(host);

    [Theory]
    [InlineData("qa-users", "create")]
    [InlineData("qa-users", "delete", "--confirm-host", "db.example.org")]
    [InlineData("qa-users", "create", "--confirm-host", "db.example.org", "--password", "x")]
    [InlineData("qa-users")]
    public void Without_the_host_confirmation_an_unknown_verb_or_an_unknown_option_it_does_not_parse(params string[] args) =>
        QaUsersCommand.TryParse(args, out _, out _, out _, out _, out _).Should().BeFalse();

    [Fact]
    public void Credentials_inside_the_repository_are_refused_and_the_temp_folder_is_fine()
    {
        var repoFile = Path.Combine(AppContext.BaseDirectory, "credentials.json");
        // the test binaries live under the repository work tree during development and CI
        QaUsersCommand.InsideGitWorkTree(repoFile).Should().Be(FindGitRoot() is not null);
        QaUsersCommand.InsideGitWorkTree(QaUsersCommand.DefaultFile).Should().BeFalse();
    }

    private static string? FindGitRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
            {
                return dir.FullName;
            }
        }

        return null;
    }
}
