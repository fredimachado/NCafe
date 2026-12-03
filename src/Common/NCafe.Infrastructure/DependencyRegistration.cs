using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NCafe.Core.MessageBus;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.Behaviors;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.Http;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using NCafe.Infrastructure.ReadModels;
using StackExchange.Redis;

namespace NCafe.Infrastructure;

public static class DependencyRegistration
{
    public static IServiceCollection AddMediatR<T>(this IServiceCollection services)
    {
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssemblyContaining<T>();
            config.AddOpenBehavior(typeof(RequestHandlerLoggingBehavior<,>));
        });

        return services;
    }

    public static IServiceCollection AddExceptionProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails()
                .AddExceptionHandler<ProblemDetailsExceptionHandler>();

        // Route and body binding failures must reach the handler outside Development too.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        return services;
    }

    public static IHostApplicationBuilder AddEventStore(this IHostApplicationBuilder builder, string connectionName)
    {
        builder.AddKurrentDBClient(connectionName);
        builder.Services.AddTransient<IRepository, EventStoreRepository>();

        return builder;
    }

    public static IHostApplicationBuilder AddRedisReadModels(this IHostApplicationBuilder builder, string connectionName)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(connectionName)))
        {
            // Fail fast. Service shouldn't be able to start with invalid configuration.
            throw new InvalidOperationException($"Invalid Redis configuration: ConnectionStrings:{connectionName} is required.");
        }

        builder.AddRedisClient(connectionName);
        builder.Services.AddOptions<ReadModelSettings>()
                        .Bind(builder.Configuration.GetSection(ReadModelSettings.SectionName))
                        .Validate(settings => ReadModelSettings.IsValidKeyPrefix(settings.KeyPrefix),
                            "ReadModels:KeyPrefix is required and may contain only lowercase letters, digits and '-'.")
                        .ValidateOnStart();
        builder.Services.AddSingleton(typeof(IReadModelRepository<>), typeof(RedisReadModelRepository<>));
        builder.Services.AddSingleton(typeof(RedisProjectionStore<>));

        return builder;
    }

    // Without session affinity, negotiation and the WebSocket can reach different instances.
    // Clients of this backplane, including use-order-hub.ts, connect directly over WebSockets.
    public static ISignalRServerBuilder AddRedisBackplane(this ISignalRServerBuilder signalR, IConfiguration configuration,
        string connectionName, string channelPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelPrefix);
        var connectionString = configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Invalid Redis configuration: ConnectionStrings:{connectionName} is required.");
        }

        return signalR.AddStackExchangeRedis(connectionString, options =>
            options.Configuration.ChannelPrefix = RedisChannel.Literal(channelPrefix));
    }

    // A durable writer for read models kept from integration messages (IReadModelWriter). Requires AddRedisReadModels,
    // which binds ReadModelSettings. One writer connection serves every model type of the service.
    public static IHostApplicationBuilder AddReadModelWriter<TModel>(this IHostApplicationBuilder builder, string connectionName)
        where TModel : AggregateReadModel
    {
        var connectionString = builder.Configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Fail fast. Service shouldn't be able to start with invalid configuration.
            throw new InvalidOperationException($"Invalid Redis configuration: ConnectionStrings:{connectionName} is required.");
        }

        // WAITAOF proves a write durable only on the one server that took it (ReadModelWriterConnection).
        if (ConfigurationOptions.Parse(connectionString).EndPoints.Count != 1)
        {
            throw new InvalidOperationException(
                $"Invalid Redis configuration: the read-model writer needs exactly one endpoint in ConnectionStrings:{connectionName}.");
        }

        if (builder.Services.Any(d => d.ServiceType == typeof(IProjectionService<TModel>)))
        {
            throw new InvalidOperationException(
                $"{typeof(TModel).Name} already has a projection; a read-model type has one writer.");
        }

        builder.Services.TryAddSingleton(_ => new ReadModelWriterConnection(connectionString));
        builder.Services.AddSingleton<IReadModelWriter<TModel>, RedisReadModelWriter<TModel>>();

        return builder;
    }

    public static IServiceCollection AddEventStoreProjectionService<TModel>(this IServiceCollection services, IConfiguration configuration)
        where TModel : ReadModel
    {
        // A writer for TModel is registered as IReadModelWriter<TModel>. Compared through the open generic, because
        // IReadModelWriter<TModel> cannot be named for a TModel that is only a ReadModel.
        if (services.Any(d => d.ServiceType.IsGenericType
                              && d.ServiceType.GetGenericTypeDefinition() == typeof(IReadModelWriter<>)
                              && d.ServiceType.GenericTypeArguments[0] == typeof(TModel)))
        {
            throw new InvalidOperationException(
                $"{typeof(TModel).Name} already has a read-model writer; a read-model type has one writer.");
        }

        if (configuration.GetValue("EventStore:EnableProjections", false))
        {
            services.AddOptions<ProjectionResubscribeSettings>()
                    .Bind(configuration.GetSection(ProjectionResubscribeSettings.SectionName))
                    .Validate(settings => settings.InitialDelay > TimeSpan.Zero,
                        "EventStore:Resubscribe:InitialDelay must be greater than zero.")
                    .Validate(settings => settings.MaxDelay >= settings.InitialDelay,
                        "EventStore:Resubscribe:MaxDelay must not be less than InitialDelay.")
                    .Validate(settings => settings.MaxDelay <= TimeSpan.FromMinutes(5),
                        "EventStore:Resubscribe:MaxDelay must not exceed 5 minutes.")
                    .ValidateOnStart();

            services.AddSingleton<IProjectionService<TModel>, EventStoreProjectionService<TModel>>();
        }

        return services;
    }

    public static IHostApplicationBuilder AddEventStoreOutboxRelay<TMapper>(this IHostApplicationBuilder builder, string connectionName)
        where TMapper : class, IOutboxMessageMapper
    {
        if (!builder.Configuration.GetValue("EventStore:EnableOutboxRelay", false))
        {
            return builder;
        }

        var connectionString = builder.Configuration.GetConnectionString(connectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Fail fast. Service shouldn't be able to start with invalid configuration.
            throw new InvalidOperationException($"Invalid EventStore configuration: ConnectionStrings:{connectionName} is required.");
        }

        builder.Services.AddKurrentDBPersistentSubscriptionsClient(connectionString);
        builder.Services.AddRabbitMqPublisher(builder.Configuration);
        builder.Services.AddSingleton<IOutboxMessageMapper, TMapper>();
        builder.Services.AddOptions<OutboxRelaySettings>()
                        .Bind(builder.Configuration.GetSection(OutboxRelaySettings.SectionName))
                        .Validate(settings => !string.IsNullOrWhiteSpace(settings.Stream),
                            "EventStore:OutboxRelay:Stream is required.")
                        .Validate(settings => !string.IsNullOrWhiteSpace(settings.GroupName),
                            "EventStore:OutboxRelay:GroupName is required.")
                        .Validate(settings => settings.InitialRetryDelay > TimeSpan.Zero && settings.InitialRetryDelay <= settings.MaxRetryDelay,
                            "EventStore:OutboxRelay:InitialRetryDelay must be greater than zero and at most MaxRetryDelay.")
                        // MessageTimeout is sized for this limit (OutboxRelaySettings).
                        .Validate(settings => settings.MaxRetryDelay <= OutboxRelaySettings.MaxRetryDelayLimit,
                            "EventStore:OutboxRelay:MaxRetryDelay must be at most 30 seconds.")
                        .Validate(settings => settings.MaxRetryCount is >= 1 and <= 100,
                            "EventStore:OutboxRelay:MaxRetryCount must be between 1 and 100.")
                        .ValidateOnStart();
        builder.Services.AddHostedService<EventStoreOutboxRelay>();

        return builder;
    }

    internal static IServiceCollection AddRabbitMqPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("RabbitMq")))
        {
            // Fail fast. Service shouldn't be able to start with invalid configuration.
            throw new InvalidOperationException("Invalid RabbitMq configuration.");
        }

        services.AddOptions<RabbitMqSettings>()
                .Bind(configuration.GetSection(RabbitMqSettings.SectionName));

        services.AddSingleton<RabbitMqPublisher>();

        return services;
    }

    public static IServiceCollection AddRabbitMqConsumerService(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqSettings>()
                .Bind(configuration.GetSection(RabbitMqSettings.SectionName))
                .Validate(settings => !string.IsNullOrWhiteSpace(settings.QueuePrefix),
                    "RabbitMq:QueuePrefix is required for RabbitMQ consumers.")
                .Validate(settings => settings.Retry is { MaxAttempts: >= 1 and <= 10 },
                    "RabbitMq:Retry:MaxAttempts must be between 1 and 10.")
                // The nine backoffs at the maximum settings total 511 seconds, below the broker's default acknowledgement timeout.
                .Validate(settings => settings.Retry is { } retry &&
                    retry.InitialDelay >= TimeSpan.Zero && retry.InitialDelay <= TimeSpan.FromSeconds(1),
                    "RabbitMq:Retry:InitialDelay must be between 0 and 1 second.")
                .ValidateOnStart();

        return services.AddSingleton<IMessageSubscriber, RabbitMqMessageSubscriber>()
                       .AddHostedService<RabbitMqConsumerService>();
    }

    public static IMessageSubscriber UseMessageSubscriber(this IApplicationBuilder app)
    {
        var messageSubscriber = app.ApplicationServices.GetService<IMessageSubscriber>();

        return messageSubscriber ??
            throw new InvalidOperationException("Message Subscriber is not registered. Make sure to call Services.AddRabbitMqConsumerService.");
    }

}
