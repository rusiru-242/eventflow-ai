namespace EventFlow.Infrastructure.Persistence.ModelBuilding;

internal static class SlugFormat
{
    public const string Sql = "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'";
}
