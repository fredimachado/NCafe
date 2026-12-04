using NCafe.Barista.Domain.Messages;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Barista.Worker.Projections;
using NCafe.Infrastructure;

// One worker per context avoids redundant projection reads. The checkpoint and subscription group allow overlap during a restart.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMQClient("rabbitmq");
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");

builder.Services.AddEventStoreProjectionService<BaristaOrder>(builder.Configuration)
                .AddHostedService<BaristaOrderProjectionService>();
builder.AddEventStoreOutboxRelay<BaristaOutboxMapper>("eventstore");

var app = builder.Build();
app.MapDefaultEndpoints();
// For container health checks: /health and /alive exist only in Development.
app.MapGet("/healthz", () => "OK");
app.Run();

public partial class Program;
