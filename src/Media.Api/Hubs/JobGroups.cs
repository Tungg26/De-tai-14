namespace Media.Api.Hubs;

public static class JobGroups
{
    public static string ForJob(string jobId) => $"job:{jobId}";

    public static string ForJob(Guid jobId) => $"job:{jobId}";
}
