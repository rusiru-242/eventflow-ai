using System.Reflection;

namespace EventFlow.Domain;

/// <summary>Marker used to locate the Domain assembly (e.g. for architecture tests).</summary>
public static class DomainAssembly
{
    public static readonly Assembly Reference = typeof(DomainAssembly).Assembly;
}
