namespace Messaging.Wolverine.RabbitMq;

/// <summary>Reports a broker or capability failure while scheduling native RabbitMQ delivery.</summary>
public sealed class RabbitMqScheduledPublishException(string message, Exception? innerException = null)
    : Exception(message, innerException);
