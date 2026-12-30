using Messaging.Models;

namespace Messaging.Wolverine.RabbitMq;

/// <summary>Sends a message to a caller-selected RabbitMQ queue.</summary>
public interface IRabbitMqQueueSender
{
    ValueTask SendAsync<TMessage>(string queueName, TMessage message, MessageSendOptions? options = null,
        CancellationToken cancellationToken = default) where TMessage : class;

    /// <summary>Schedules a JSON message on a RabbitMQ 4.4 or later quorum queue and awaits broker confirmation.</summary>
    ValueTask ScheduleAsync<TMessage>(string queueName, TMessage message, DateTimeOffset deliverAtUtc,
        CancellationToken cancellationToken = default) where TMessage : class;
}
