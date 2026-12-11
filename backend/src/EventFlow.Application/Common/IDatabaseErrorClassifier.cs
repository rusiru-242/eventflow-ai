namespace EventFlow.Application.Common;

/// <summary>Classifies a database exception without exposing provider-specific types to callers.</summary>
public interface IDatabaseErrorClassifier
{
    DatabaseErrorKind Classify(Exception exception);
}
