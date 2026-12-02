namespace NCafe.Core.Exceptions;

public sealed class AggregateConflictException(Type aggregateType, Guid aggregateId, Exception innerException = null)
    : Exception($"{aggregateType.Name} '{aggregateId}' was changed by someone else.", innerException)
{
    public Type AggregateType { get; } = aggregateType;
    public Guid AggregateId { get; } = aggregateId;
}
