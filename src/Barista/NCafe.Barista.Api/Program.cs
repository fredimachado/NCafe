using MediatR;
using Microsoft.AspNetCore.ResponseCompression;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Api.Projections;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Barista.Domain.Queries;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddRabbitMQClient("rabbitmq");

// Add services to the container.
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");
builder.Services.AddEventStoreProjectionService<BaristaOrder>(builder.Configuration)
                .AddHostedService<BaristaOrderProjectionService>();

builder.AddEventStoreOutboxRelay<BaristaOutboxMapper>("eventstore");

builder.Services.AddRabbitMqConsumerService(builder.Configuration);
builder.Services.AddScoped<CashierMessagesSubscriber>();

builder.Services.AddMediatR<PlaceOrder>();
builder.Services.AddExceptionProblemDetails();

builder.Services.AddEndpointsApiExplorer()
                .AddSwaggerGen();

builder.Services.AddSignalR()
                .AddRedisBackplane(builder.Configuration, "redis", channelPrefix: "barista");
builder.Services.AddResponseCompression(opts =>
{
    opts.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
        ["application/octet-stream"]);
});

var app = builder.Build();
app.UseExceptionHandler();

app.UseMessageSubscriber()
   .Subscribe<OrderPlacedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderCanceledMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message))
   .Subscribe<OrderRemakeRequestedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<CashierMessagesSubscriber>().Handle(message));

app.MapDefaultEndpoints();

app.UseResponseCompression();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/orders", async (IMediator mediator) =>
{
    var result = await mediator.Send(new GetOrders());
    return Results.Ok(result);
})
.WithName("GetOrders");

app.MapPost("/orders/started", async (IMediator mediator, StartOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("StartPreparation");

app.MapPost("/orders/prepared", async (IMediator mediator, CompleteOrder command) =>
{
    await mediator.Send(command);
    return Results.Created("/orders", null);
})
.WithName("CompletePreparation");

app.MapHub<OrderHub>("/orderHub");

app.MapGet("/healthz", () => "OK");

app.Run();
