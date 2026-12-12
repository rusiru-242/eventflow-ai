using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace EventFlow.IntegrationTests;

/// <summary>
/// The OpenAPI document is committed (backend/src/EventFlow.Api/openapi/v1.json) so the web app can generate its
/// API types from it (npm run gen:api). This test fails when the API and the committed file disagree.
/// Regenerate with <c>UPDATE_OPENAPI=1 dotnet test --filter OpenApiDocumentTests</c>, then run gen:api in frontend/.
/// </summary>
public sealed class OpenApiDocumentTests : IDisposable
{
    public const string UpdateVariable = "UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ApiFactory factory = new();

    public OpenApiDocumentTests() => factory.Settings["Swagger:Enabled"] = "true";

    public static string CommittedPath => RepoPaths.File("backend", "src", "EventFlow.Api", "openapi", "v1.json");

    [Fact]
    public async Task Committed_openapi_document_matches_the_api()
    {
        using var client = factory.CreateClient();
        var live = Normalize(await client.GetStringAsync(new Uri("/swagger/v1/swagger.json", UriKind.Relative)));

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CommittedPath)!);
            await File.WriteAllTextAsync(CommittedPath, live);
        }

        File.Exists(CommittedPath).Should().BeTrue($"run with {UpdateVariable}=1 to create {CommittedPath}");
        var committed = (await File.ReadAllTextAsync(CommittedPath)).Replace("\r\n", "\n", StringComparison.Ordinal);
        committed.Should().Be(live, $"the API changed: run `{UpdateVariable}=1 dotnet test --filter OpenApiDocumentTests`, then `npm run gen:api` in frontend/");
    }

    /// <summary>Stable formatting: two-space indent, LF line endings, a final newline, and no server URLs.</summary>
    private static string Normalize(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node.Remove("servers");
        return node.ToJsonString(Pretty).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    public void Dispose() => factory.Dispose();
}
