using System.Net;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests;

/// <summary>The API, connected as the runtime role eventflow_app to a local test database, is ready.</summary>
public class HealthWithDatabaseTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    [InlineData("/health/live")]
    public async Task Health_endpoints_are_healthy_with_a_reachable_database(string path)
    {
        await using var factory = new DatabaseApiFactory(fixture.AppConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("""{"status":"Healthy"}""");
    }
}
