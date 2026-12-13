using System.Text.Json.Nodes;
using FluentAssertions;

namespace EventFlow.UnitTests.Venues;

/// <summary>
/// The API's shipped configuration keeps the normal rate limits: appsettings.json sets them, and no environment file
/// raises them. (The integration test host raises the global limit for itself only; see RateLimitConfigurationTests.)
/// </summary>
public class RateLimitSettingsTests
{
    private static JsonNode? RateLimiting(string file) =>
        JsonNode.Parse(File.ReadAllText(RepoPaths.File("backend", "src", "EventFlow.Api", file)))?["RateLimiting"];

    [Fact]
    public void Appsettings_sets_the_normal_limits()
    {
        var limits = RateLimiting("appsettings.json")!;
        limits["PermitLimit"]!.GetValue<int>().Should().Be(1000);
        limits["WindowSeconds"]!.GetValue<int>().Should().Be(60);
        limits["Auth"]!["LoginPerMinute"]!.GetValue<int>().Should().Be(10);
        limits["Auth"]!["RegisterPerMinute"]!.GetValue<int>().Should().Be(5);
        limits["Auth"]!["ForgotPasswordPerMinute"]!.GetValue<int>().Should().Be(3);
        limits["Auth"]!["RefreshPerMinute"]!.GetValue<int>().Should().Be(30);
    }

    [Fact]
    public void No_environment_file_changes_the_limits()
    {
        var dir = RepoPaths.File("backend", "src", "EventFlow.Api");
        foreach (var file in Directory.GetFiles(dir, "appsettings.*.json").Select(Path.GetFileName))
        {
            RateLimiting(file!).Should().BeNull($"{file} must not change the rate limits");
        }
    }
}
