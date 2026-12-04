using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Worker.Projections;
using NCafe.Infrastructure;

// One worker per context avoids redundant projection reads. The checkpoint and subscription group allow overlap during a restart.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMQClient("rabbitmq");
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");

builder.Services.AddEventStoreProjectionService<Order>(builder.Configuration)
                .AddHostedService<OrderProjectionService>();
builder.AddEventStoreOutboxRelay<CashierOutboxMapper>("eventstore");

var app = builder.Build();
app.MapDefaultEndpoints();
// For container health checks: /health and /alive exist only in Development.
app.MapGet("/healthz", () => "OK");
app.Run();

public partial class Program;
