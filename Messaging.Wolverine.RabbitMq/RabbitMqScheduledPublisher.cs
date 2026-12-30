using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Wolverine.Util;

namespace Messaging.Wolverine.RabbitMq;

internal sealed class RabbitMqScheduledPublisher(string connectionString) : IDisposable, IAsyncDisposable
{
    private static readonly Version MinimumVersion = new(4, 4);
    private readonly SemaphoreSlim gate = new(1);
    private IConnection? connection;

    public async ValueTask SendAsync<TMessage>(string queueName, TMessage message, DateTimeOffset deliverAtUtc,
        CancellationToken cancellationToken) where TMessage : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        ArgumentNullException.ThrowIfNull(message);
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (connection is not { IsOpen: true })
            {
                if (connection is not null)
                    await connection.DisposeAsync();
                var factory = new ConnectionFactory { Uri = new Uri(connectionString), AutomaticRecoveryEnabled = false };
                connection = await factory.CreateConnectionAsync("CommandQ scheduled delivery", cancellationToken);
            }

            if (connection.ServerProperties is not { } properties ||
                !properties.TryGetValue("version", out var value) || value is not byte[] version ||
                !Version.TryParse(Encoding.UTF8.GetString(version), out var server) || server < MinimumVersion)
                throw new RabbitMqScheduledPublishException("Native scheduled delivery requires RabbitMQ 4.4 or later.");

            await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(
                publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
            long milliseconds = deliverAtUtc.ToUnixTimeMilliseconds();
            if (deliverAtUtc.Ticks % TimeSpan.TicksPerMillisecond != 0)
                milliseconds++;
            var delivery = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                Type = typeof(TMessage).ToMessageTypeName(),
                MessageId = Guid.NewGuid().ToString(),
                Headers = new Dictionary<string, object?> { ["x-opt-delivery-time"] = milliseconds }
            };
            await channel.BasicPublishAsync(string.Empty, queueName, mandatory: true, delivery,
                JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web), cancellationToken);
        }
        catch (RabbitMQClientException exception)
        {
            throw new RabbitMqScheduledPublishException("RabbitMQ did not confirm the scheduled message.", exception);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        connection?.Dispose();
        gate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (connection is not null)
            await connection.DisposeAsync();
        gate.Dispose();
    }
}
