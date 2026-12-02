var builder = DistributedApplication.CreateBuilder(args);

var eventStore = builder.AddKurrentDB("eventstore")
    .WithDataVolume()
    .WithEnvironment("KURRENTDB_ENABLE_ATOM_PUB_OVER_HTTP", "true"); // https://github.com/EventStore/EventStore/issues/2640

var rabbitMq = builder.AddRabbitMQ("rabbitmq")
    .WithDataVolume()
    .WithManagementPlugin();

#pragma warning disable ASPIREDOTNETPROJECT001
builder.AddDotnetProject("admin-api", "../../Admin/NCafe.Admin.Api/NCafe.Admin.Api.csproj")
    .WithReference(eventStore)
    .WaitFor(eventStore);

var cashierProject = builder.AddDotnetProject("cashier-api", "../../Cashier/NCafe.Cashier.Api/NCafe.Cashier.Api.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WaitFor(eventStore)
    .WaitFor(rabbitMq);

builder.AddDotnetProject("barista-api", "../../Barista/NCafe.Barista.Api/NCafe.Barista.Api.csproj")
    .WithReference(eventStore)
    .WithReference(rabbitMq)
    .WaitFor(cashierProject);

builder.AddDotnetProject("web-ui", "../../UI/NCafe.Web/NCafe.Web.csproj")
    .WithExternalHttpEndpoints();
#pragma warning restore ASPIREDOTNETPROJECT001

builder.Build().Run();
