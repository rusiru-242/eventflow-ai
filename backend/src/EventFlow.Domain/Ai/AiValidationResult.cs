using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_validation_results</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiValidationResult : Entity, IAppendOnly
{
    public Guid ProposalId { get; set; }
    public required string RuleCode { get; set; }
    public ValidationSeverity Severity { get; set; }
    public bool Passed { get; set; }
    public required string Message { get; set; }
    public string Details { get; set; } = "{}";
}
