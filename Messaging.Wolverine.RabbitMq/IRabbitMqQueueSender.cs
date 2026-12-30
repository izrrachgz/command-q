using Messaging.Models;

namespace Messaging.Wolverine.RabbitMq;

/// <summary>Sends a message to a caller-selected RabbitMQ queue.</summary>
public interface IRabbitMqQueueSender
{
    ValueTask SendAsync<TMessage>(string queueName, TMessage message, MessageSendOptions? options = null,
        CancellationToken cancellationToken = default) where TMessage : class;
}
