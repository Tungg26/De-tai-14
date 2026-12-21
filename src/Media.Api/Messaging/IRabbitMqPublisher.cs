using Media.Messaging;

namespace Media.Api.Messaging;

public interface IRabbitMqPublisher
{
    Task PublishJobAsync(VideoJobQueuedMessage message, CancellationToken ct = default);
}
