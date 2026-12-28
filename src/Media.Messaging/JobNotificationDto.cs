namespace Media.Messaging;

public sealed record JobNotificationDto(
    Guid JobId,
    Guid VideoId,
    string TaskType,
    string Status,
    int Progress,
    string OutputResult,
    DateTimeOffset CompletedAt);
