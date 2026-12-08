namespace Media.Api.Contracts;

public sealed record VideoDto(
    Guid Id,
    string Title,
    string FileName,
    string Status,
    DateTimeOffset UploadedAt);
