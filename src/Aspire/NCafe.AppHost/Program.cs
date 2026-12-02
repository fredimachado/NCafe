var builder = DistributedApplication.CreateBuilder(args);

var eventStore = builder.AddKurrentDB("eventstore")
    .WithDataVolume()
    .WithEnvironment("KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP", "true"); // https://github.com/EventStore/EventStore/issues/2640

var rabbitMq = builder.AddRabbitMQ("rabbitmq")
    .WithDataVolume()
    .WithManagementPlugin();

var redis = builder.AddRedis("redis")
    .WithDataVolume();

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
    .WaitFor(redis);

var baristaApi = builder.AddDotnetProject("barista-api", "../../Barista/NCafe.Barista.Api/NCafe.Barista.Api.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WithReference(redis)
    .WaitFor(redis)
    .WaitFor(cashierApi);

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

builder.Build().Run();
