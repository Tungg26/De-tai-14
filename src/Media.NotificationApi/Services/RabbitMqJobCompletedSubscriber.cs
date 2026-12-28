using System.Text;
using System.Text.Json;
using Media.Messaging;
using Media.NotificationApi.Hubs;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Media.NotificationApi.Services;

public sealed class RabbitMqJobCompletedSubscriber : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly NotificationStore _notificationStore;
    private readonly IHubContext<VideoJobHub> _hubContext;
    private readonly ILogger<RabbitMqJobCompletedSubscriber> _logger;

    public RabbitMqJobCompletedSubscriber(
        IConfiguration configuration,
        NotificationStore notificationStore,
        IHubContext<VideoJobHub> hubContext,
        ILogger<RabbitMqJobCompletedSubscriber> logger)
    {
        _configuration = configuration;
        _notificationStore = notificationStore;
        _hubContext = hubContext;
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

                await channel.ExchangeDeclareAsync(
                    exchange: MessagingNames.MediaEventsExchange,
                    type: ExchangeType.Topic,
                    durable: true,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);

                await channel.QueueDeclareAsync(
                    queue: MessagingNames.NotificationQueue,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: null,
                    cancellationToken: stoppingToken);

                await channel.QueueBindAsync(
                    queue: MessagingNames.NotificationQueue,
                    exchange: MessagingNames.MediaEventsExchange,
                    routingKey: MessagingNames.VideoJobCompletedRoutingKey,
                    arguments: null,
                    cancellationToken: stoppingToken);

                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: 1,
                    global: false,
                    cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    await HandleEventAsync(channel, eventArgs, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: MessagingNames.NotificationQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation(
                    "Subscribed queue '{QueueName}' to exchange '{ExchangeName}' with routing key '{RoutingKey}'.",
                    MessagingNames.NotificationQueue,
                    MessagingNames.MediaEventsExchange,
                    MessagingNames.VideoJobCompletedRoutingKey);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("RabbitMqJobCompletedSubscriber is shutting down.");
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

    private async Task HandleEventAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken stoppingToken)
    {
        VideoJobCompletedEvent? completedEvent;

        try
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
            completedEvent = JsonSerializer.Deserialize<VideoJobCompletedEvent>(payload);
        }
        catch (JsonException ex)
        {
            _logger.LogError(
                ex,
                "Failed to deserialize VideoJobCompletedEvent (DeliveryTag={DeliveryTag}). Sending NACK (requeue=false).",
                eventArgs.DeliveryTag);

            await SafeNackAsync(channel, eventArgs.DeliveryTag, requeue: false);
            return;
        }

        if (completedEvent is null)
        {
            _logger.LogWarning(
                "Received null VideoJobCompletedEvent (DeliveryTag={DeliveryTag}). Sending NACK (requeue=false).",
                eventArgs.DeliveryTag);

            await SafeNackAsync(channel, eventArgs.DeliveryTag, requeue: false);
            return;
        }

        var notification = new JobNotificationDto(
            JobId: completedEvent.JobId,
            VideoId: completedEvent.VideoId,
            TaskType: completedEvent.TaskType,
            Status: completedEvent.Status,
            Progress: completedEvent.Progress,
            OutputResult: completedEvent.OutputResult,
            CompletedAt: completedEvent.CompletedAt);

        // Khu trung lap co ban theo JobId de tranh xu ly trung khi RabbitMQ redeliver
        if (!_notificationStore.TryAdd(notification))
        {
            _logger.LogInformation(
                "Duplicate VideoJobCompletedEvent skipped for job {JobId}. Sending ACK.",
                completedEvent.JobId);

            await channel.BasicAckAsync(
                deliveryTag: eventArgs.DeliveryTag,
                multiple: false,
                cancellationToken: stoppingToken);
            return;
        }

        try
        {
            var groupName = JobGroups.ForJob(completedEvent.JobId);

            await _hubContext.Clients
                .Group(groupName)
                .SendAsync("JobCompleted", notification, stoppingToken);

            _logger.LogInformation(
                "Stored notification and pushed SignalR 'JobCompleted' to group '{GroupName}' for job {JobId}.",
                groupName,
                completedEvent.JobId);

            await channel.BasicAckAsync(
                deliveryTag: eventArgs.DeliveryTag,
                multiple: false,
                cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _notificationStore.TryRemove(completedEvent.JobId);
            _logger.LogWarning(
                "Stopped while pushing notification for job {JobId}; removed from store for redelivery.",
                completedEvent.JobId);
        }
        catch (Exception ex)
        {
            _notificationStore.TryRemove(completedEvent.JobId);
            _logger.LogError(
                ex,
                "Failed to push SignalR notification for job {JobId} (DeliveryTag={DeliveryTag}). Sending NACK (requeue=true).",
                completedEvent.JobId,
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
}
