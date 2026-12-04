using NCafe.Admin.Domain.Messages;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Admin.Worker.Projections;
using NCafe.Infrastructure;

// One worker per context avoids redundant projection reads. The checkpoint and subscription group allow overlap during a restart.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMQClient("rabbitmq");
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");

builder.Services.AddEventStoreProjectionService<Product>(builder.Configuration)
                .AddHostedService<ProductProjectionService>();
builder.AddEventStoreOutboxRelay<AdminOutboxMapper>("eventstore");

var app = builder.Build();
app.MapDefaultEndpoints();
// For container health checks: /health and /alive exist only in Development.
app.MapGet("/healthz", () => "OK");
app.Run();

public partial class Program;
