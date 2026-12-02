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
builder.Services.AddEventStoreProjectionService<BaristaOrder>(builder.Configuration)
                .AddInMemoryReadModelRepository<BaristaOrder>()
                .AddHostedService<BaristaOrderProjectionService>();

builder.Services.AddRabbitMqConsumerService(builder.Configuration);
builder.Services.AddScoped<OrderPlacedSubscriber>();

builder.Services.AddMediatR<PlaceOrder>();
builder.Services.AddExceptionProblemDetails();

builder.Services.AddEndpointsApiExplorer()
                .AddSwaggerGen();

var corsPolicyName = "AllowAll";
builder.Services.AddCors(options =>
{
    options.AddPolicy(corsPolicyName,
        builder =>
        {
            builder.AllowAnyOrigin()
                   .AllowAnyMethod()
                   .AllowAnyHeader();
        });
});

builder.Services.AddSignalR();
builder.Services.AddResponseCompression(opts =>
{
    opts.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
        ["application/octet-stream"]);
});

var app = builder.Build();
app.UseExceptionHandler();

app.UseMessageSubscriber()
   .Subscribe<OrderPlacedMessage>((serviceProvider, message) => serviceProvider.GetRequiredService<OrderPlacedSubscriber>().Handle(message));

app.MapDefaultEndpoints();

app.UseResponseCompression();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors(corsPolicyName);

app.MapGet("/orders", async (IMediator mediator) =>
{
    var result = await mediator.Send(new GetOrders());
    return Results.Ok(result);
})
.WithName("GetOrders");

app.MapPost("/orders/prepared", async (IMediator mediator, CompleteOrder command) =>
{
    await mediator.Send(command);
    return Results.Created("/orders", null);
})
.WithName("CompletePreparation");

app.MapHub<OrderHub>("/orderHub");

app.MapGet("/healthz", () => "OK");

app.Run();
