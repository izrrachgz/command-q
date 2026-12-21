using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Persistence.Migrations.Configuration;
using Persistence.Migrations.DependencyInjection;
using Persistence.Migrations.Execution;
using Time.Extensions;

namespace Persistence.Migrations.Extensions;

public static class MigrationServiceExtensions
{
    /// <summary>Registers a separately owned database. The owner identifier must remain stable across hosts.</summary>
    public static MigrationBuilder AddCommandQMigrations(
        this IServiceCollection services, string owner, Func<IServiceProvider, MigrationConnection> connectionFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(connectionFactory);
        if (owner.Length > 128) throw new ArgumentException("Database owner is too long.", nameof(owner));
        if (services.Any(service => service.ServiceType == typeof(MigrationBuilder) && Equals(service.ServiceKey, owner)))
            throw new InvalidOperationException($"Migrations for '{owner}' are already registered.");

        services.AddTimeServices();
        var builder = new MigrationBuilder(owner, connectionFactory);
        services.AddKeyedSingleton(owner, builder);
        return builder;
    }

    /// <summary>Applies outstanding migrations while exclusively owning the database migration lock.</summary>
    public static Task RunMigrationsAsync(this IServiceProvider services, string owner, CancellationToken cancellationToken = default) =>
        ExecuteAsync(services, owner, true, cancellationToken);

    /// <summary>Checks current history and schema without creating or applying migrations.</summary>
    public static Task VerifyMigrationsAsync(this IServiceProvider services, string owner, CancellationToken cancellationToken = default) =>
        ExecuteAsync(services, owner, false, cancellationToken);

    private static async Task ExecuteAsync(IServiceProvider services, string owner, bool apply, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var registration = provider.GetRequiredKeyedService<MigrationBuilder>(owner);
        var runner = new MigrationRunner(
            registration, registration.ConnectionFactory(provider), provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<MigrationRunner>>());
        await runner.RunAsync(apply, cancellationToken);
    }
}
