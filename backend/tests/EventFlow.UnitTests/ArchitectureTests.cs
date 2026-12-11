using EventFlow.Application;
using EventFlow.Domain;
using FluentAssertions;

namespace EventFlow.UnitTests;

public class ArchitectureTests
{
    [Fact]
    public void Domain_should_not_reference_any_other_EventFlow_project()
    {
        var references = DomainAssembly.Reference.GetReferencedAssemblies().Select(a => a.Name);

        references.Should().NotContain(name => name != null && name.StartsWith("EventFlow.", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_should_only_reference_Domain_among_EventFlow_projects()
    {
        var eventFlowReferences = ApplicationAssembly.Reference.GetReferencedAssemblies()
            .Select(a => a.Name)
            .Where(name => name != null && name.StartsWith("EventFlow.", StringComparison.Ordinal));

        eventFlowReferences.Should().BeSubsetOf(["EventFlow.Domain"]);
    }
}
