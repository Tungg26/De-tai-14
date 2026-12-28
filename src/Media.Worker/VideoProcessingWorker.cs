using System.Text;
using System.Text.Json;
using Media.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Media.Worker;

public sealed class VideoProcessingWorker : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<VideoProcessingWorker> _logger;

    public VideoProcessingWorker(
        IConfiguration configuration,
        ILogger<VideoProcessingWorker> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hostName = _configuration["RabbitMQ:HostName"] ?? "localhost";
        var factory = new ConnectionFactory
        {
            HostName = hostName
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _logger.LogInformation("Connecting to RabbitMQ at '{HostName}'...", hostName);

                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await channel.QueueDeclareAsync(
                    queue: MessagingNames.VideoJobsQueue,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);

                await channel.ExchangeDeclareAsync(
                    exchange: MessagingNames.MediaEventsExchange,
                    type: ExchangeType.Topic,
                    durable: true,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);

                // Chi nhan 1 job moi lan de dieu tiet tai
                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: 1,
                    global: false,
                    cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    await HandleMessageAsync(channel, eventArgs, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: MessagingNames.VideoJobsQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation(
                    "Media.Worker is listening on queue '{QueueName}' (prefetchCount=1) and publishing events to exchange '{ExchangeName}'.",
                    MessagingNames.VideoJobsQueue,
                    MessagingNames.MediaEventsExchange);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Media.Worker is shutting down.");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to connect or consume from RabbitMQ at '{HostName}'. Retrying in 3 seconds...",
                    hostName);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken stoppingToken)
    {
        VideoJobQueuedMessage? message;
        (TimeSpan Delay, string ExpectedOutput) plan;

        try
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
            message = JsonSerializer.Deserialize<VideoJobQueuedMessage>(payload);

            if (message is null)
            {
                throw new InvalidOperationException("Deserialized VideoJobQueuedMessage was null.");
            }

            plan = GetSimulationPlan(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Invalid job message DeliveryTag={DeliveryTag}. Sending NACK (requeue=false).",
                eventArgs.DeliveryTag);

            await SafeNackAsync(channel, eventArgs.DeliveryTag, requeue: false);
            return;
        }

        try
        {
            _logger.LogInformation(
                "Start processing job {JobId} | TaskType: {TaskType} | FileName: {FileName}",
                message.JobId,
                message.TaskType,
                message.FileName);

            await Task.Delay(plan.Delay, stoppingToken);

            var completedEvent = new VideoJobCompletedEvent(
                JobId: message.JobId,
                VideoId: message.VideoId,
                TaskType: message.TaskType,
                Status: "completed",
                Progress: 100,
                OutputResult: plan.ExpectedOutput,
                CompletedAt: DateTimeOffset.UtcNow);

            _logger.LogInformation(
                "Completed job {JobId} ({TaskType}) in {DurationSeconds}s -> Output: {OutputResult}",
                completedEvent.JobId,
                completedEvent.TaskType,
                plan.Delay.TotalSeconds,
                completedEvent.OutputResult);

            var eventBody = JsonSerializer.SerializeToUtf8Bytes(completedEvent);
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                MessageId = completedEvent.JobId.ToString(),
                Type = nameof(VideoJobCompletedEvent)
            };

            await channel.BasicPublishAsync(
                exchange: MessagingNames.MediaEventsExchange,
                routingKey: MessagingNames.VideoJobCompletedRoutingKey,
                mandatory: false,
                basicProperties: properties,
                body: eventBody,
                cancellationToken: stoppingToken);

            _logger.LogInformation(
                "Published {EventType} for job {JobId} to exchange '{ExchangeName}' with routing key '{RoutingKey}'.",
                nameof(VideoJobCompletedEvent),
                completedEvent.JobId,
                MessagingNames.MediaEventsExchange,
                MessagingNames.VideoJobCompletedRoutingKey);

            // CHI ACK sau khi publish su kien thanh cong
            await channel.BasicAckAsync(
                deliveryTag: eventArgs.DeliveryTag,
                multiple: false,
                cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Job {JobId} processing was canceled due to worker shutdown.", message.JobId);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to process or publish completion event for job {JobId} (DeliveryTag={DeliveryTag}). Sending NACK (requeue=true).",
                message.JobId,
                eventArgs.DeliveryTag);

            await SafeNackAsync(channel, eventArgs.DeliveryTag, requeue: true);
        }
    }

    private async Task SafeNackAsync(IChannel channel, ulong deliveryTag, bool requeue)
    {
        try
        {
            await channel.BasicNackAsync(
                deliveryTag: deliveryTag,
                multiple: false,
                requeue: requeue,
                cancellationToken: CancellationToken.None);
        }
        catch (Exception nackEx)
        {
            _logger.LogError(
                nackEx,
                "Failed to send BasicNackAsync for DeliveryTag={DeliveryTag} (requeue={Requeue}).",
                deliveryTag,
                requeue);
        }
    }

    private static (TimeSpan Delay, string ExpectedOutput) GetSimulationPlan(VideoJobQueuedMessage message) =>
        message.TaskType.ToLowerInvariant() switch
        {
            "thumbnail" => (TimeSpan.FromSeconds(2), $"/storage/{message.VideoId}/thumbnail_output.jpg"),
            "metadata" => (TimeSpan.FromSeconds(1), $"/storage/{message.VideoId}/metadata_output.json"),
            "transcode" => (TimeSpan.FromSeconds(3), $"/storage/{message.VideoId}/transcode_output.mp4"),
            _ => throw new InvalidOperationException($"Unsupported task type '{message.TaskType}'.")
        };
}
