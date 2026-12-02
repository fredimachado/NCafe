using MediatR;
using NCafe.Cashier.Api.Projections;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddRabbitMQClient("rabbitmq");

// Add services to the container.
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");
builder.Services.AddEventStoreProjectionService<Product>(builder.Configuration)
                .AddHostedService<ProductProjectionService>();

builder.AddEventStoreOutboxRelay<CashierOutboxMapper>("eventstore");

builder.Services.AddMediatR<CreateOrder>();
builder.Services.AddExceptionProblemDetails();

builder.Services.AddEndpointsApiExplorer()
                .AddSwaggerGen();

var app = builder.Build();
app.UseExceptionHandler();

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

app.MapPost("/orders", async (IMediator mediator, CreateOrder command) =>
{
    var orderId = await mediator.Send(command);
    return Results.Created("/orders", orderId);
})
.WithName("CreateOrder");

app.MapPost("/orders/add-item", async (IMediator mediator, AddItemToOrder command) =>
{
    await mediator.Send(command);
    return Results.Accepted();
})
.WithName("AddItemToOrder");

app.MapPost("/orders/remove-item", async (IMediator mediator, RemoveItemFromOrder command) =>
    {
        await mediator.Send(command);
        return Results.Accepted();
    })
    .WithName("RemoveItemFromOrder");

app.MapPost("/orders/place", async (IMediator mediator, PlaceOrder command) =>
{
    await mediator.Send(command);
    return Results.Accepted();
})
.WithName("PlaceOrder");

app.MapGet("/healthz", () => "OK");

app.Run();

public partial class Program;
