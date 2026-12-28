using Microsoft.AspNetCore.SignalR;

namespace Media.NotificationApi.Hubs;

public sealed class VideoJobHub : Hub
{
    public async Task WatchJob(string jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId))
        {
            throw new HubException("jobId must not be empty.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, JobGroups.ForJob(jobId.Trim()));
    }
}
