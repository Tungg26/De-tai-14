namespace Media.Messaging;

public static class MessagingNames
{
    public const string VideoJobsQueue = "video_jobs_queue";
    public const string MediaEventsExchange = "media.events";
    public const string VideoJobCompletedRoutingKey = "video.job.completed";
    public const string NotificationQueue = "media.notifications.job-completed";
}
