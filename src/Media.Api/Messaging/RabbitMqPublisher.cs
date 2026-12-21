using System.Text.Json;
using Media.Messaging;
using RabbitMQ.Client;

namespace Media.Api.Messaging;

public sealed class RabbitMqPublisher : IRabbitMqPublisher, IAsyncDisposable
{
    private readonly ConnectionFactory _factory;
    private readonly ILogger<RabbitMqPublisher> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private IConnection? _connection;
    private IChannel? _channel;

    public RabbitMqPublisher(
        IConfiguration configuration,
        ILogger<RabbitMqPublisher> logger)
    {
        var hostName = configuration["RabbitMQ:HostName"] ?? "localhost";
        _factory = new ConnectionFactory
        {
            HostName = hostName
        };
        _logger = logger;
    }

    public async Task PublishJobAsync(VideoJobQueuedMessage message, CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct);
        try
        {
            var channel = await EnsureChannelAsync(ct);

            var body = JsonSerializer.SerializeToUtf8Bytes(message);
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json"
            };

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: QueueNames.VideoJobs,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: ct);

            _logger.LogInformation(
                "Published job {JobId} ({TaskType}) for file '{FileName}' to queue '{QueueName}'.",
                message.JobId,
                message.TaskType,
                message.FileName,
                QueueNames.VideoJobs);
        }
        catch
        {
            await ResetConnectionAsync();
            throw;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<IChannel> EnsureChannelAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return _channel;
        }

        await ResetConnectionAsync();

        _connection = await _factory.CreateConnectionAsync(ct);
        _channel = await _connection.CreateChannelAsync(cancellationToken: ct);

        await _channel.QueueDeclareAsync(
            queue: QueueNames.VideoJobs,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: ct);

        return _channel;
    }

    private async Task ResetConnectionAsync()
    {
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync();
            }
            catch
            {
                // Ignore cleanup errors during reset
            }
            _channel = null;
        }

        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch
            {
                // Ignore cleanup errors during reset
            }
            _connection = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            await ResetConnectionAsync();
        }
        finally
        {
            _syncLock.Release();
            _syncLock.Dispose();
        }
    }
}
