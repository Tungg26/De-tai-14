namespace Media.Api.Contracts;

public sealed record JobStatusMessage(
    Guid JobId,
    Guid VideoId,
    string TaskType,
    string Status,
    int Progress,
    string? OutputResult,
    DateTimeOffset UpdatedAt);
