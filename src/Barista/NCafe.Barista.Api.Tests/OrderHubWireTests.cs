using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FakeItEasy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Messages;
using NCafe.Core.Exceptions;
using Shouldly;
using HubOrder = NCafe.Shared.Hubs.Order;

namespace NCafe.Barista.Api.Tests;

public class OrderHubWireTests(BaristaWebApplicationFactory<Program> factory)
    : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task PlacedOrder_ReachesAScreenAsReceiveOrder()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.Save(A<BaristaOrder>.That.Matches(order => order.Id == id)))
            .Returns(0L);
        await using var screen = await ScreenConnection.Open(factory, "ReceiveOrder");
        using var scope = factory.Services.CreateScope();
        var subscriber = scope.ServiceProvider.GetRequiredService<CashierMessagesSubscriber>();

        await subscriber.Handle(new OrderPlacedMessage(id, [new OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], "Ada"));

        var payload = await screen.Next("ReceiveOrder", id);
        payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["customer", "id", "orderItems", "orderPlacedAt", "preparationStartedAt", "remake", "version"]);
        payload.GetProperty("id").GetGuid().ShouldBe(id);
        payload.GetProperty("customer").GetString().ShouldBe("Ada");
        payload.GetProperty("orderPlacedAt").TryGetDateTimeOffset(out _).ShouldBeTrue();
        payload.GetProperty("preparationStartedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        payload.GetProperty("version").GetInt64().ShouldBe(0);
        payload.GetProperty("remake").GetInt32().ShouldBe(0);
        var item = payload.GetProperty("orderItems").EnumerateArray().ShouldHaveSingleItem();
        item.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["name", "quantity"]);
        item.GetProperty("name").GetString().ShouldBe("Latte");
        item.GetProperty("quantity").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task CanceledOrder_ReachesAScreenAsOrderCanceled()
    {
        var id = Guid.NewGuid();
        var order = new BaristaOrder(id, [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], "Ada");
        A.CallTo(() => factory.FakeRepository.GetLatest<BaristaOrder>(id)).Returns(order);
        await using var screen = await ScreenConnection.Open(factory, "OrderCanceled");
        using var scope = factory.Services.CreateScope();
        var subscriber = scope.ServiceProvider.GetRequiredService<CashierMessagesSubscriber>();

        await subscriber.Handle(new OrderCanceledMessage(id, DateTimeOffset.UtcNow));

        var payload = await screen.Next("OrderCanceled", id);
        var property = payload.EnumerateObject().ShouldHaveSingleItem();
        property.Name.ShouldBe("id");
        property.Value.GetGuid().ShouldBe(id);
    }

    [Fact]
    public async Task StartOrder_ReachesEveryScreenAsOrderStarted()
    {
        var order = LoadedOrder();
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveReply = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        A.CallTo(() => factory.FakeRepository.Save(A<BaristaOrder>.That.Matches(saved => saved.Id == order.Id)))
            .Invokes(() => saveEntered.TrySetResult())
            .Returns(saveReply.Task);
        var other = LoadedOrder();
        ExpectSave(other, 1);
        using var client = factory.CreateClient();
        await using var first = await ScreenConnection.Open(factory, "OrderStarted");
        await using var second = await ScreenConnection.Open(factory, "OrderStarted");

        var request = Post(client, "/orders/started", order.Id, 0);
        try
        {
            await saveEntered.Task.WaitAsync(Timeout);
            // A different start reaches both screens while the first save is still blocked.
            using var otherResponse = await Post(client, "/orders/started", other.Id, 0);
            await AssertAccepted(otherResponse, 1);
            await AssertNextOrder(first, "OrderStarted", other.Id);
            await AssertNextOrder(second, "OrderStarted", other.Id);
        }
        finally
        {
            saveReply.TrySetResult(1);
        }

        using var response = await request;
        await AssertAccepted(response, 1);
        var payload = await AssertNextOrder(first, "OrderStarted", order.Id);
        var secondPayload = await AssertNextOrder(second, "OrderStarted", order.Id);
        secondPayload.GetRawText().ShouldBe(payload.GetRawText());
        payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["customer", "id", "orderItems", "orderPlacedAt", "preparationStartedAt", "remake", "version"]);
        payload.GetProperty("version").GetInt64().ShouldBe(1);
        payload.GetProperty("remake").GetInt32().ShouldBe(0);
        payload.GetProperty("customer").GetString().ShouldBe(order.Customer);
        payload.GetProperty("orderPlacedAt").GetDateTimeOffset().ShouldBe(order.OrderPlacedAt!.Value);
        payload.GetProperty("preparationStartedAt").GetDateTimeOffset().ShouldBe(order.PreparationStartedAt!.Value);
        var item = payload.GetProperty("orderItems").EnumerateArray().ShouldHaveSingleItem();
        item.GetProperty("name").GetString().ShouldBe("Latte");
        item.GetProperty("quantity").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task CompleteOrder_ReachesEveryScreenAsOrderCompleted()
    {
        var order = LoadedOrder();
        ExpectSave(order, 3);
        using var client = factory.CreateClient();
        await using var first = await ScreenConnection.Open(factory, "OrderCompleted");
        await using var second = await ScreenConnection.Open(factory, "OrderCompleted");

        using var response = await Post(client, "/orders/prepared", order.Id, 0);

        AssertCreated(response);
        var payload = await AssertNextOrder(first, "OrderCompleted", order.Id);
        var secondPayload = await AssertNextOrder(second, "OrderCompleted", order.Id);
        secondPayload.GetRawText().ShouldBe(payload.GetRawText());
        payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ShouldBe(["id", "version"]);
        payload.GetProperty("version").GetInt64().ShouldBe(3);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task RefusedStart_ReachesNoScreen(HttpStatusCode status)
    {
        using var client = factory.CreateClient();
        await using var screen = await ScreenConnection.Open(factory, "OrderStarted");
        await AssertRefused(client, "/orders/started", status);

        var order = LoadedOrder();
        ExpectSave(order, 1);
        using var response = await Post(client, "/orders/started", order.Id, 0);
        await AssertAccepted(response, 1);
        await AssertNextOrder(screen, "OrderStarted", order.Id);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task RefusedComplete_ReachesNoScreen(HttpStatusCode status)
    {
        using var client = factory.CreateClient();
        await using var screen = await ScreenConnection.Open(factory, "OrderCompleted");
        await AssertRefused(client, "/orders/prepared", status);

        var order = LoadedOrder();
        ExpectSave(order, 1);
        using var response = await Post(client, "/orders/prepared", order.Id, 0);
        AssertCreated(response);
        await AssertNextOrder(screen, "OrderCompleted", order.Id);
    }

    [Fact]
    public async Task StartingAStartedTicket_ReachesNoScreen()
    {
        var started = LoadedOrder(version: 1, prepare: order => order.StartPreparation());
        using var client = factory.CreateClient();
        await using var screen = await ScreenConnection.Open(factory, "OrderStarted");
        using var noOp = await Post(client, "/orders/started", started.Id, 1);
        await AssertAccepted(noOp, 1);

        var order = LoadedOrder();
        ExpectSave(order, 1);
        using var response = await Post(client, "/orders/started", order.Id, 0);
        await AssertAccepted(response, 1);
        await AssertNextOrder(screen, "OrderStarted", order.Id);
    }

    [Fact]
    public async Task CompletingACompletedTicket_ReachesNoScreen()
    {
        var completed = LoadedOrder(version: 1, prepare: order => order.CompletePreparation());
        using var client = factory.CreateClient();
        await using var screen = await ScreenConnection.Open(factory, "OrderCompleted");
        using var noOp = await Post(client, "/orders/prepared", completed.Id, 1);
        AssertCreated(noOp);

        var order = LoadedOrder();
        ExpectSave(order, 1);
        using var response = await Post(client, "/orders/prepared", order.Id, 0);
        AssertCreated(response);
        await AssertNextOrder(screen, "OrderCompleted", order.Id);
    }

    [Fact]
    public async Task StartOrder_SucceedsWhenTheScreensCannotBeTold()
    {
        var order = LoadedOrder();
        ExpectSave(order, 1);
        var clients = A.Fake<IOrderHubClient>();
        var failure = new TimeoutException("Backplane did not answer.");
        var send = A.CallTo(() => clients.OrderStarted(A<HubOrder>.That.Matches(payload => payload.Id == order.Id)));
        send.ThrowsAsync(failure);
        var logger = A.Fake<ILogger<BoardAnnouncer>>();
        using var withFailingHub = WithHub(clients, logger);
        using var client = withFailingHub.CreateClient();

        using var response = await Post(client, "/orders/started", order.Id, 0);

        await AssertAccepted(response, 1);
        send.MustHaveHappenedOnceExactly();
        AssertWarning(logger, failure, order.Id);
    }

    [Fact]
    public async Task CompleteOrder_SucceedsWhenTheSendIsCanceled()
    {
        var order = LoadedOrder();
        ExpectSave(order, 1);
        var clients = A.Fake<IOrderHubClient>();
        var failure = new OperationCanceledException("Backplane canceled the send.");
        var send = A.CallTo(() => clients.OrderCompleted(new Shared.Hubs.CompletedOrder(order.Id, 1)));
        send.ThrowsAsync(failure);
        var logger = A.Fake<ILogger<BoardAnnouncer>>();
        using var withFailingHub = WithHub(clients, logger);
        using var client = withFailingHub.CreateClient();

        using var response = await Post(client, "/orders/prepared", order.Id, 0);

        AssertCreated(response);
        send.MustHaveHappenedOnceExactly();
        AssertWarning(logger, failure, order.Id);
    }

    private WebApplicationFactory<Program> WithHub(IOrderHubClient clients, ILogger<BoardAnnouncer> logger)
    {
        var hub = A.Fake<IHubContext<OrderHub, IOrderHubClient>>();
        A.CallTo(() => hub.Clients.All).Returns(clients);
        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(hub);
            services.AddSingleton(logger);
        }));
    }

    private static void AssertWarning(ILogger<BoardAnnouncer> logger, Exception failure, Guid orderId)
    {
        var call = Fake.GetCalls(logger).ShouldHaveSingleItem();
        call.Method.Name.ShouldBe(nameof(ILogger.Log));
        call.Arguments[0].ShouldBe(LogLevel.Warning);
        call.Arguments[3].ShouldBeSameAs(failure);
        call.Arguments[2].ShouldBeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>().ShouldNotBeNull()
            .ShouldContain(entry => entry.Key == "OrderId" && Equals(entry.Value, orderId));
    }

    private BaristaOrder LoadedOrder(long version = 0, Action<BaristaOrder>? prepare = null)
    {
        var order = new BaristaOrder(Guid.NewGuid(), [new(Guid.NewGuid(), "Latte", 2, 3.5m)], "Ada");
        prepare?.Invoke(order);
        A.CallTo(() => factory.FakeRepository.GetById<BaristaOrder>(order.Id, version)).Returns(order);
        return order;
    }

    private void ExpectSave(BaristaOrder order, long revision) =>
        A.CallTo(() => factory.FakeRepository.Save(A<BaristaOrder>.That.Matches(saved => saved.Id == order.Id))).Returns(revision);

    private async Task AssertRefused(HttpClient client, string path, HttpStatusCode status)
    {
        var id = Guid.NewGuid();
        var load = A.CallTo(() => factory.FakeRepository.GetById<BaristaOrder>(id, 0));
        if (status == HttpStatusCode.Conflict)
        {
            load.ThrowsAsync(new AggregateConflictException(typeof(BaristaOrder), id));
        }
        else if (status == HttpStatusCode.NotFound)
        {
            load.Returns(Task.FromResult<BaristaOrder>(null!));
        }

        using var response = status == HttpStatusCode.BadRequest
            ? await client.PostAsJsonAsync(path, new { OrderId = id })
            : await Post(client, path, id, 0);
        response.StatusCode.ShouldBe(status);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, Guid id, long version) =>
        client.PostAsJsonAsync(path, new { OrderId = id, Version = version });

    private static async Task AssertAccepted(HttpResponseMessage response, long version)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"version":{{version}}}""");
    }

    private static void AssertCreated(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location?.OriginalString.ShouldBe("/orders");
    }

    private static async Task<JsonElement> AssertNextOrder(ScreenConnection screen, string method, Guid expectedId)
    {
        var payload = await screen.Next(method);
        payload.GetProperty("id").GetGuid().ShouldBe(expectedId);
        return payload;
    }
}
