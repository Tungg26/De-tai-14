namespace Media.Api.Contracts;

public sealed record VideoJobDto(
    Guid Id,
    Guid VideoId,
    string TaskType,
    string Status,
    string? OutputResult,
    DateTimeOffset CreatedAt);
