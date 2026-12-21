namespace Media.Messaging;

public sealed record VideoJobQueuedMessage(
    Guid JobId,
    Guid VideoId,
    string FileName,
    string TaskType,
    DateTimeOffset CreatedAt);
