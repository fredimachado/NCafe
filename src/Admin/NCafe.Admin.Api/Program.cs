using MediatR;
using NCafe.Admin.Api.Projections;
using NCafe.Admin.Domain.Commands;
using NCafe.Admin.Domain.Messages;
using NCafe.Admin.Domain.Queries;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddRabbitMQClient("rabbitmq");

// Add services to the container.
builder.AddEventStore("eventstore");
builder.AddRedisReadModels("redis");
builder.Services.AddEventStoreProjectionService<Product>(builder.Configuration)
                .AddHostedService<ProductProjectionService>();

builder.AddEventStoreOutboxRelay<AdminOutboxMapper>("eventstore");

builder.Services.AddMediatR<CreateProduct>();
builder.Services.AddExceptionProblemDetails();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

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

app.MapPost("/products", async (IMediator mediator, CreateProduct command) =>
{
    await mediator.Send(command);
    return Results.Created("/products", null);
})
.WithName("CreateProduct");

// version is the revision the screen showed; a non-nullable query parameter makes it required (400 when missing).
app.MapDelete("/products/{id}", async (IMediator mediator, Guid id, long version) =>
{
    await mediator.Send(new DeleteProduct(id, version));
    return Results.NoContent();
}).WithName("DeleteProduct");

// version is the revision the screen showed (ProductChanges makes it required).
app.MapPut("/products/{id}", async (IMediator mediator, Guid id, ProductChanges changes) =>
    Results.Ok(await mediator.Send(new ChangeProduct(id, changes.Name, changes.Description, changes.Price, changes.Version))))
.WithName("ChangeProduct");

app.MapGet("/healthz", () => "OK");

app.Run();
