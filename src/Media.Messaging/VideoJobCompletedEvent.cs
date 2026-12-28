namespace Media.Messaging;

public sealed record VideoJobCompletedEvent(
    Guid JobId,
    Guid VideoId,
    string TaskType,
    string Status,
    int Progress,
    string OutputResult,
    DateTimeOffset CompletedAt);
