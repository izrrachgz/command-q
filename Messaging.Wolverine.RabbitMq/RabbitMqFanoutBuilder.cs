using Wolverine;
using Wolverine.RabbitMQ;

namespace Messaging.Wolverine.RabbitMq
{
    /// <summary>Registers routes for a separate RabbitMQ connection with externally managed fanout topology.</summary>
    public sealed class RabbitMqFanoutBuilder
    {
        private readonly WolverineOptions _options;
        private readonly BrokerName _broker;
        private readonly HashSet<(Type MessageType, string Exchange)> _routes = [];
        private readonly HashSet<string> _queues = new(StringComparer.Ordinal);

        internal RabbitMqFanoutBuilder(WolverineOptions options, BrokerName broker)
        {
            _options = options;
            _broker = broker;
        }

        /// <summary>Registers a publisher-confirmed route to an existing exchange on this connection.</summary>
        public RabbitMqFanoutBuilder RouteToFanout<TMessage>(string exchange) where TMessage : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exchange);
            if (_routes.Add((typeof(TMessage), exchange)))
                _options.PublishMessage<TMessage>().ToRabbitExchangeOnNamedBroker(_broker, exchange)
                    .ExternallyOwned().SendInline();
            return this;
        }

        /// <summary>Listens to an existing, bound queue with an ordered, endpoint-specific handler.</summary>
        public RabbitMqFanoutBuilder AddFanoutSubscriber<TMessage, THandler>(string queue)
            where TMessage : class
            where THandler : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(queue);
            if (!_queues.Add(queue))
                throw new InvalidOperationException($"Queue '{queue}' already has a worker registration on broker '{_broker}'.");

            _options.Discovery.IncludeType<THandler>();
            _options.ListenToRabbitQueueOnNamedBroker(_broker, queue)
                .ExternallyOwned()
                .DefaultIncomingMessage<TMessage>()
                .PreFetchCount(1)
                .ProcessInline()
                .AddStickyHandler(typeof(THandler));
            return this;
        }
    }
}
