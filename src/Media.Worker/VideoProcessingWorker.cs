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
                    queue: QueueNames.VideoJobs,
                    durable: true,
                    exclusive: false,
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
                    queue: QueueNames.VideoJobs,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                _logger.LogInformation(
                    "Media.Worker is listening on queue '{QueueName}' (prefetchCount=1).",
                    QueueNames.VideoJobs);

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
        try
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
            var message = JsonSerializer.Deserialize<VideoJobQueuedMessage>(payload);

            if (message is null)
            {
                throw new InvalidOperationException("Deserialized VideoJobQueuedMessage was null.");
            }

            _logger.LogInformation(
                "Start processing job {JobId} | TaskType: {TaskType} | FileName: {FileName}",
                message.JobId,
                message.TaskType,
                message.FileName);

            var (processingDelay, expectedOutput) = GetSimulationPlan(message);

            await Task.Delay(processingDelay, stoppingToken);

            _logger.LogInformation(
                "Completed job {JobId} ({TaskType}) in {DurationSeconds}s -> Expected Output: {OutputResult}",
                message.JobId,
                message.TaskType,
                processingDelay.TotalSeconds,
                expectedOutput);

            await channel.BasicAckAsync(
                deliveryTag: eventArgs.DeliveryTag,
                multiple: false,
                cancellationToken: stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Job processing was canceled due to worker shutdown.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while processing message DeliveryTag={DeliveryTag}. Sending NACK (requeue=false).", eventArgs.DeliveryTag);

            try
            {
                await channel.BasicNackAsync(
                    deliveryTag: eventArgs.DeliveryTag,
                    multiple: false,
                    requeue: false,
                    cancellationToken: CancellationToken.None);
            }
            catch (Exception nackEx)
            {
                _logger.LogError(nackEx, "Failed to send BasicNackAsync for DeliveryTag={DeliveryTag}.", eventArgs.DeliveryTag);
            }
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
