using Messaging.Models;
using Wolverine;
using Wolverine.RabbitMQ;

namespace Messaging.Wolverine.RabbitMq;

internal sealed class RabbitMqQueueSender(IMessageBus messageBus, RabbitMqScheduledPublisher scheduled) : IRabbitMqQueueSender
{
    public async ValueTask SendAsync<TMessage>(string queueName, TMessage message, MessageSendOptions? options = null,
        CancellationToken cancellationToken = default) where TMessage : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        var endpoint = messageBus.EndpointFor(RabbitMqEndpointUri.Queue(queueName));
        await endpoint.SendAsync(message, WolverineMessageSender.CreateDeliveryOptions(options)).AsTask().WaitAsync(cancellationToken);
    }

    public ValueTask ScheduleAsync<TMessage>(string queueName, TMessage message, DateTimeOffset deliverAtUtc,
        CancellationToken cancellationToken = default) where TMessage : class =>
        scheduled.SendAsync(queueName, message, deliverAtUtc, cancellationToken);
}
