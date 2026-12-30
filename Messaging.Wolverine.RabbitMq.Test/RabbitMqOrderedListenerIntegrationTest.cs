using System.Threading.Channels;
using Messaging.Abstractions;
using Messaging.Wolverine.RabbitMq.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;
using Xunit;

namespace Messaging.Wolverine.RabbitMq.Test;

public sealed class RabbitMqOrderedListenerIntegrationTest
{
    [Fact]
    public async Task EachFanoutQueueInvokesOnlyItsRegisteredHandler()
    {
        var connection = Environment.GetEnvironmentVariable("COMMANDQ_TEST_RABBITMQ");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(connection), "Requires a disposable RabbitMQ broker.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var deliveries = Channel.CreateUnbounded<string>();
        var exchange = $"commandq-test-{Guid.NewGuid():N}";
        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services => services.AddSingleton(deliveries.Writer))
            .UseWolverine(options =>
            {
                options.Discovery.DisableConventionalDiscovery();
                var rabbit = options.UseCommandQMessagingWithRabbitMq(connection!, settings => settings.AutoProvision = true);
                rabbit.RouteToFanout<Probe>(exchange)
                    .AddFanoutSubscriber<Probe, FirstHandler>(exchange, $"{exchange}-first")
                    .AddFanoutSubscriber<Probe, SecondHandler>(exchange, $"{exchange}-second");
            })
            .Build();

        await host.StartAsync(token);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageSender>().PublishAsync(new Probe("event"), cancellationToken: token);

        var observed = new[] { await deliveries.Reader.ReadAsync(token), await deliveries.Reader.ReadAsync(token) };
        Assert.Equal(new[] { "first:event", "second:event" }, observed.Order());
        using var duplicateWindow = CancellationTokenSource.CreateLinkedTokenSource(token);
        duplicateWindow.CancelAfter(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await deliveries.Reader.ReadAsync(duplicateWindow.Token));
        await host.StopAsync(token);
    }

    public sealed record Probe(string Name);

    public sealed class FirstHandler(ChannelWriter<string> deliveries)
    {
        public ValueTask Handle(Probe message) => deliveries.WriteAsync($"first:{message.Name}");
    }

    public sealed class SecondHandler(ChannelWriter<string> deliveries)
    {
        public ValueTask Handle(Probe message) => deliveries.WriteAsync($"second:{message.Name}");
    }
}
