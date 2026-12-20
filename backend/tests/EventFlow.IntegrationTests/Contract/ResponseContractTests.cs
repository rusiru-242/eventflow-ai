using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Contract;

/// <summary>
/// Contract test: what the running API answers must fit the schema the committed OpenAPI document promises (types, required
/// properties, enum names, no undocumented properties). Covers every GET without path parameters for every demo role, plus the
/// event-scoped GETs for a real event. A drift between code and document fails here even when the document-diff test is regenerated.
/// </summary>
public class ResponseContractTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static readonly string[] Roles =
    [
        EventKit.Admin, EventKit.Organizer, EventKit.Attendee, EventKit.Approver, EventKit.VenueManager, EventKit.ResourceManager,
    ];

    private readonly EventKit kit = new(fixture);
    private readonly JsonNode document = JsonNode.Parse(File.ReadAllText(OpenApiDocumentTests.CommittedPath))!;

    [Fact]
    public async Task Every_parameterless_GET_answers_with_the_documented_shape_for_every_role()
    {
        var failures = new List<string>();
        var checkedResponses = 0;
        foreach (var role in Roles)
        {
            var token = await kit.TokenAsync(role);
            foreach (var (path, item) in document["paths"]!.AsObject())
            {
                if (path.Contains('{', StringComparison.Ordinal) || item!["get"] is not { } get)
                {
                    continue;
                }

                var url = RequiredQuery(get, path);
                using var response = await AuthApi.GetAsync(kit.Client, url, token);
                checkedResponses += await CheckAsync(role, "GET " + path, response, get, failures);
            }
        }

        checkedResponses.Should().BeGreaterThan(100, "most GETs answer 200 to at least one role");
        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task Event_scoped_GETs_answer_with_the_documented_shape()
    {
        var (eventId, _) = await kit.PublishedEventAsync();
        var failures = new List<string>();
        var checkedResponses = 0;
        foreach (var role in new[] { EventKit.Organizer, EventKit.Admin })
        {
            var token = await kit.TokenAsync(role);
            foreach (var (path, item) in document["paths"]!.AsObject())
            {
                if (!path.Contains("{eventId}", StringComparison.Ordinal) || path.Count(c => c == '{') != 1 || item!["get"] is not { } get)
                {
                    continue;
                }

                var url = RequiredQuery(get, path.Replace("{eventId}", eventId.ToString(), StringComparison.Ordinal));
                using var response = await AuthApi.GetAsync(kit.Client, url, token);
                checkedResponses += await CheckAsync(role, "GET " + path, response, get, failures);
            }
        }

        checkedResponses.Should().BeGreaterThan(5);
        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task Problem_responses_carry_the_documented_problem_fields()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        using var response = await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{Guid.NewGuid()}", token);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var body = await EventKit.JsonAsync(response);
        body["type"]!.GetValue<string>().Should().StartWith("urn:eventflow:problems:");
        body["status"]!.GetValue<int>().Should().Be(404);
        body["title"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
    }

    private static string RequiredQuery(JsonNode get, string url)
    {
        var required = (get["parameters"]?.AsArray() ?? [])
            .Where(p => p!["in"]!.GetValue<string>() == "query" && p["required"]?.GetValue<bool>() == true)
            .Select(p => p!["name"]!.GetValue<string>() + "=" + (p["schema"]!["type"]!.GetValue<string>() == "integer" ? "1" : "2027-01-01T00:00:00Z"))
            .ToArray();
        return required.Length == 0 ? url : url + "?" + string.Join('&', required);
    }

    private async Task<int> CheckAsync(string role, string operation, HttpResponseMessage response, JsonNode get, List<string> failures)
    {
        var status = (int)response.StatusCode;
        if (status >= 500)
        {
            failures.Add($"{role} {operation}: server error {status}");
            return 0;
        }

        if (status != 200)
        {
            return 0;
        }

        var schema = get["responses"]?["200"]?["content"]?["application/json"]?["schema"];
        if (schema is null)
        {
            return 0; // file downloads and the like declare no JSON body
        }

        var text = await response.Content.ReadAsStringAsync();
        var errors = new List<string>();
        Validate(JsonNode.Parse(text), schema, "$", errors);
        failures.AddRange(errors.Take(3).Select(e => $"{role} {operation}: {e}"));
        return 1;
    }

    private JsonNode Resolve(JsonNode schema)
    {
        while (schema["$ref"] is { } reference)
        {
            var name = reference.GetValue<string>().Split('/')[^1];
            schema = document["components"]!["schemas"]![name]!;
        }

        return schema;
    }

    private void Validate(JsonNode? value, JsonNode schemaNode, string at, List<string> errors, bool optional = false)
    {
        var schema = Resolve(schemaNode);
        if (value is null)
        {
            // OpenAPI 3.0 from Swashbuckle drops "nullable" on a $ref (nullable enums, nested records); a property that is not "required" may be null.
            if (!optional && schema["nullable"]?.GetValue<bool>() != true && schemaNode["nullable"]?.GetValue<bool>() != true)
            {
                errors.Add($"{at}: null where the document does not allow it");
            }

            return;
        }

        switch (schema["type"]?.GetValue<string>())
        {
            case "string":
                if (value.GetValueKind() != JsonValueKind.String)
                {
                    errors.Add($"{at}: expected string, got {value.GetValueKind()}");
                }
                else if (schema["enum"] is JsonArray names && !names.Any(n => n!.GetValue<string>() == value.GetValue<string>()))
                {
                    errors.Add($"{at}: '{value}' is not a documented enum name");
                }

                break;
            case "integer":
                if (value.GetValueKind() != JsonValueKind.Number || value.ToJsonString().Contains('.', StringComparison.Ordinal))
                {
                    errors.Add($"{at}: expected integer, got {value.ToJsonString()}");
                }

                break;
            case "number":
                if (value.GetValueKind() != JsonValueKind.Number)
                {
                    errors.Add($"{at}: expected number, got {value.GetValueKind()}");
                }

                break;
            case "boolean":
                if (value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                {
                    errors.Add($"{at}: expected boolean, got {value.GetValueKind()}");
                }

                break;
            case "array":
                if (value is not JsonArray array)
                {
                    errors.Add($"{at}: expected array, got {value.GetValueKind()}");
                    break;
                }

                for (var i = 0; i < array.Count && schema["items"] is { } items; i++)
                {
                    Validate(array[i], items, $"{at}[{i}]", errors);
                }

                break;
            case "object" or null when schema["properties"] is not null || schema["type"]?.GetValue<string>() == "object":
                ValidateObject(value, schema, at, errors);
                break;
        }
    }

    private void ValidateObject(JsonNode value, JsonNode schema, string at, List<string> errors)
    {
        if (value is not JsonObject obj)
        {
            errors.Add($"{at}: expected object, got {value.GetValueKind()}");
            return;
        }

        var properties = schema["properties"]?.AsObject();
        foreach (var required in (schema["required"]?.AsArray() ?? []).Select(r => r!.GetValue<string>()))
        {
            if (!obj.ContainsKey(required))
            {
                errors.Add($"{at}: required property '{required}' is missing");
            }
        }

        foreach (var (name, child) in obj)
        {
            if (properties is not null && properties.TryGetPropertyValue(name, out var propertySchema))
            {
                Validate(child, propertySchema!, $"{at}.{name}", errors, !(schema["required"]?.AsArray().Any(r => r!.GetValue<string>() == name) ?? false));
            }
            else if (schema["additionalProperties"] is JsonObject extra)
            {
                Validate(child, extra, $"{at}.{name}", errors);
            }
            else if (properties is not null && schema["additionalProperties"]?.GetValue<bool>() != true)
            {
                errors.Add($"{at}: '{name}' is not in the document");
            }
        }
    }
}
