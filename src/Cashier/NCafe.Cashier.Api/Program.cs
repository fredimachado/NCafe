using MediatR;
using NCafe.Cashier.Api.Messaging;
using NCafe.Cashier.Api.Payments;
using NCafe.Cashier.Api.Projections;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddRabbitMQClient("rabbitmq");

// Add services to the container.
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");
// The product catalog is kept from Admin's product messages; Cashier reads no stream it does not own.
builder.AddReadModelWriter<Product>("redis");

builder.Services.AddEventStoreProjectionService<Order>(builder.Configuration)
                .AddHostedService<OrderProjectionService>();

builder.AddEventStoreOutboxRelay<CashierOutboxMapper>("eventstore");

builder.Services.AddRabbitMqConsumerService(builder.Configuration);
builder.Services.AddScoped<ProductMessagesSubscriber>();
builder.Services.AddScoped<BaristaMessagesSubscriber>();

builder.Services.AddMediatR<CreateOrder>();
builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
builder.Services.AddExceptionProblemDetails();

builder.Services.AddEndpointsApiExplorer()
                .AddSwaggerGen();

var app = builder.Build();
app.UseExceptionHandler();

app.UseMessageSubscriber()
   .Subscribe<ProductCreatedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<ProductMessagesSubscriber>().Handle(message))
   .Subscribe<ProductChangedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<ProductMessagesSubscriber>().Handle(message))
   .Subscribe<ProductDeletedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<ProductMessagesSubscriber>().Handle(message))
   .Subscribe<OrderPreparationStartedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<BaristaMessagesSubscriber>().Handle(message))
   .Subscribe<OrderPreparedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<BaristaMessagesSubscriber>().Handle(message));

app.MapDefaultEndpoints();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/products", async (IMediator mediator) =>
{
    var result = await mediator.Send(new GetProducts());
    return Results.Ok(result);
})
.WithName("GetProducts");

app.MapGet("/orders", async (IMediator mediator) => Results.Ok(await mediator.Send(new GetOrders())))
.WithName("GetOrders");

app.MapGet("/orders/ready", async (IMediator mediator) => Results.Ok(await mediator.Send(new GetReadyOrders())))
.WithName("GetReadyOrders");

app.MapPost("/orders", async (IMediator mediator, CreateOrder command) =>
    Results.Created("/orders", await mediator.Send(command)))
.WithName("CreateOrder");

app.MapPost("/orders/add-item", async (IMediator mediator, AddItemToOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("AddItemToOrder");

app.MapPost("/orders/remove-item", async (IMediator mediator, RemoveItemFromOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("RemoveItemFromOrder");

app.MapPost("/orders/place", async (IMediator mediator, PlaceOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("PlaceOrder");

app.MapPost("/orders/pay", async (IMediator mediator, PayForOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("PayForOrder");

app.MapPost("/orders/hand-over", async (IMediator mediator, HandOverOrder command) =>
{
    await mediator.Send(command);
    return Results.Accepted();
})
.WithName("HandOverOrder");

app.MapPost("/orders/cancel", async (IMediator mediator, CancelOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("CancelOrder");

app.MapPost("/orders/remake", async (IMediator mediator, RequestRemake command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("RequestRemake");

app.MapPost("/orders/refund", async (IMediator mediator, RefundOrder command) =>
    Results.Accepted(value: await mediator.Send(command)))
.WithName("RefundOrder");

app.MapGet("/healthz", () => "OK");

app.Run();

public partial class Program;
