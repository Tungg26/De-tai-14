namespace Media.Api.Contracts;

public sealed record CreateVideoRequest(
    string Title,
    string FileName);
