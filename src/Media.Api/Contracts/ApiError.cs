namespace Media.Api.Contracts;

public sealed record ApiError(
    string Code,
    string Message);
