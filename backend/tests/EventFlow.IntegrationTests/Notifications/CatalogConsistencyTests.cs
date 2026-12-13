using System.Reflection;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Notifications;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Notifications;

/// <summary>
/// The outbox types, the router and the preference catalog must agree: a type missing from one of them would otherwise
/// only fail at runtime (a dead-lettered message, or a preferences request that throws).
/// </summary>
public class CatalogConsistencyTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private static readonly string[] OutboxConstants =
    [
        .. typeof(OutboxTypes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!),
    ];

    [Fact]
    public void Every_outbox_type_is_a_catalog_type_with_an_audience_and_the_reverse()
    {
        NotificationCatalog.Types.Should().BeEquivalentTo(OutboxConstants);
        NotificationCatalog.Audience.Keys.Should().BeEquivalentTo(OutboxConstants);
    }

    [Fact]
    public async Task The_router_routes_exactly_the_types_the_catalog_has_an_audience_for()
    {
        var routerType = typeof(NotificationCatalog).Assembly.GetType("EventFlow.Infrastructure.Notifications.OutboxRouter", throwOnError: true)!;
        var route = routerType.GetMethod("RouteAsync")!;
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var router = ActivatorUtilities.CreateInstance(scope.ServiceProvider, routerType);

        async Task<bool> RoutesAsync(string type)
        {
            var task = (Task)route.Invoke(router, [type, "{}", CancellationToken.None])!;
            await task;
            return task.GetType().GetProperty("Result")!.GetValue(task) is not null;
        }

        foreach (var type in NotificationCatalog.Audience.Keys)
        {
            (await RoutesAsync(type)).Should().BeTrue($"OutboxRouter must handle {type}");
        }

        (await RoutesAsync("unknown.type")).Should().BeFalse("an unknown type is dead-lettered");
    }
}
