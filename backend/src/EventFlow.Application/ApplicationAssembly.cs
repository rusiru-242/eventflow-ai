using System.Reflection;

namespace EventFlow.Application;

/// <summary>Marker used to locate the Application assembly (e.g. for scanning and architecture tests).</summary>
public static class ApplicationAssembly
{
    public static readonly Assembly Reference = typeof(ApplicationAssembly).Assembly;
}
