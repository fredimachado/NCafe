using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.Behaviors;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.Http;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using NCafe.Infrastructure.ReadModels;
using RabbitMQ.Client;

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

    public static IServiceCollection AddEventStoreProjectionService<TModel>(this IServiceCollection services, IConfiguration configuration)
        where TModel : ReadModel
    {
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

    public static IServiceCollection AddRabbitMqPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("RabbitMq")))
        {
            // Fail fast. Service shouldn't be able to start with invalid configuration.
            throw new InvalidOperationException("Invalid RabbitMq configuration.");
        }

        services.AddOptions<RabbitMqSettings>()
                .Bind(configuration.GetSection(RabbitMqSettings.SectionName));

        services.AddSingleton<IBusPublisher, RabbitMqPublisher>();

        if (configuration.GetValue("RabbitMq:InitializeExchange", false))
        {
            InitializeRabbitMqExchange(services);
        }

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

    private static void InitializeRabbitMqExchange(IServiceCollection services)
    {
        using var scope = services.BuildServiceProvider().CreateScope();
        var connection = scope.ServiceProvider.GetRequiredService<IConnection>();
        var settings = scope.ServiceProvider.GetRequiredService<IOptions<RabbitMqSettings>>();

        using var channel = connection.CreateChannelAsync().GetAwaiter().GetResult();
        channel.ExchangeDeclareAsync(exchange: ExchangeNameProvider.Get(settings.Value.ExchangeName),
                                     type: ExchangeType.Topic,
                                     durable: true,
                                     autoDelete: false).GetAwaiter().GetResult();
    }

}
