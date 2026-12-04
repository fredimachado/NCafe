var builder = DistributedApplication.CreateBuilder(args);

var eventStore = builder.AddKurrentDB("eventstore")
    .WithDataVolume()
    .WithEnvironment("KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP", "true"); // https://github.com/EventStore/EventStore/issues/2640

var rabbitMq = builder.AddRabbitMQ("rabbitmq")
    .WithDataVolume()
    .WithManagementPlugin();

var redis = builder.AddRedis("redis")
    .WithDataVolume()
    .WithArgs(AppendOnlyPersistence);

var adminApi = builder.AddDotnetProject("admin-api", "../../Admin/NCafe.Admin.Api/NCafe.Admin.Api.csproj")
    .WithReference(eventStore)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(redis);

var cashierApi = builder.AddDotnetProject("cashier-api", "../../Cashier/NCafe.Cashier.Api/NCafe.Cashier.Api.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq)
    .WaitFor(redis)
    .WithHttpHealthCheck("/alive");

// Two competing instances: one shared queue, one read model, hub messages through Redis (see https://fredimachado.github.io/NCafe/services/barista/replicas).
var baristaApi = builder.AddDotnetProject("barista-api", "../../Barista/NCafe.Barista.Api/NCafe.Barista.Api.csproj")
    .WithReplicas(2)
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq);

// Admin and Barista publish with mandatory routing. Cashier answers /alive after it binds the queues they publish to.
builder.AddDotnetProject("admin-worker", "../../Admin/NCafe.Admin.Worker/NCafe.Admin.Worker.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq)
    .WaitFor(redis)
    .WaitFor(cashierApi)
    .WithHttpHealthCheck("/alive");

// Waiting for Barista would block on both replicas. Cashier's relay retries until either replica binds the shared queues.
builder.AddDotnetProject("cashier-worker", "../../Cashier/NCafe.Cashier.Worker/NCafe.Cashier.Worker.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq)
    .WaitFor(redis)
    .WithHttpHealthCheck("/alive");

builder.AddDotnetProject("barista-worker", "../../Barista/NCafe.Barista.Worker/NCafe.Barista.Worker.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq)
    .WaitFor(redis)
    .WaitFor(cashierApi)
    .WithHttpHealthCheck("/alive");

// These API resource names match the service-discovery destinations in the gateway configuration.
var gateway = builder.AddDotnetProject("gateway", "../../Gateway/NCafe.Gateway/NCafe.Gateway.csproj",
        options => options.LaunchProfileName = "aspire")
    .WithReference(adminApi)
    .WithReference(cashierApi)
    .WithReference(baristaApi)
    .WithExternalHttpEndpoints();

var webUi = builder.AddViteApp("web-ui", "../../UI/NCafe.Web")
    .WithReference(gateway)
    .WithExternalHttpEndpoints();

gateway.WithEnvironment("Cors__AllowedOrigins__0", webUi.GetEndpoint("http"));
// Aspire's proxy spreads Barista's replicas per TCP connection; without reuse every forwarded request picks a replica.
gateway.WithEnvironment("Upstream__PooledConnectionLifetime", "00:00:00");

builder.Build().Run();

// An append-only file fsynced every second, so a crash or kill loses about one second of read-model commits instead
// of up to a minute of RDB snapshot. Aspire 17 has no API for it. Its own callback lists the redis-server arguments
// first and later joins them into `/bin/sh -c "redis-server ..."`, so these flags join that command line.
static void AppendOnlyPersistence(CommandLineArgsCallbackContext context)
{
    if (context.Args is not [string and "redis-server", ..])
    {
        throw new InvalidOperationException("The redis-server arguments were not found, so append-only persistence cannot be enabled.");
    }

    context.Args.Add("--appendonly");
    context.Args.Add("yes");
    context.Args.Add("--appendfsync");
    context.Args.Add("everysec");
}
