using System.Collections.Concurrent;
using Media.Messaging;

namespace Media.NotificationApi.Services;

public sealed class NotificationStore
{
    private readonly ConcurrentDictionary<Guid, JobNotificationDto> _notifications = new();

    public bool TryAdd(JobNotificationDto notification) =>
        _notifications.TryAdd(notification.JobId, notification);

    public bool TryRemove(Guid jobId) =>
        _notifications.TryRemove(jobId, out _);

    public bool TryGet(Guid jobId, out JobNotificationDto? notification) =>
        _notifications.TryGetValue(jobId, out notification);
}
