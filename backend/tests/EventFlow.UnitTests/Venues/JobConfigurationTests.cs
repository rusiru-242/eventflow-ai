using System.Text.Json.Nodes;
using EventFlow.Infrastructure.Jobs;
using FluentAssertions;

namespace EventFlow.UnitTests.Venues;

/// <summary>
/// Development disables every recurring job (they would keep the Neon dev database awake); other environments keep
/// the defaults of appsettings.json, where every job is enabled.
/// </summary>
public class JobConfigurationTests
{
    private static JsonNode? Jobs(string file) =>
        JsonNode.Parse(File.ReadAllText(RepoPaths.File("backend", "src", "EventFlow.Api", file)))?["Jobs"];

    [Fact]
    public void Every_job_is_disabled_in_Development()
    {
        var jobs = Jobs("appsettings.Development.json");
        foreach (var name in JobsDependencyInjection.JobNames)
        {
            jobs?[name]?["Enabled"]?.GetValue<bool>().Should().Be(false, $"{name} must be disabled in Development");
            jobs?[name]?["Enabled"].Should().NotBeNull($"appsettings.Development.json must list {name}");
        }
    }

    [Fact]
    public void Every_job_is_enabled_by_default()
    {
        var jobs = Jobs("appsettings.json");
        foreach (var name in JobsDependencyInjection.JobNames)
        {
            (jobs?[name]?["Enabled"]?.GetValue<bool>() ?? true).Should().BeTrue($"{name} keeps its default outside Development");
        }
    }
}
