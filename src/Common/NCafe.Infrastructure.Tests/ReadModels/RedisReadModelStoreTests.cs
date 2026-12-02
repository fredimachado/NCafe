using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.ReadModels;
using NCafe.Infrastructure.Tests.Fixtures;
using Shouldly;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.ReadModels;

public sealed class RedisReadModelStoreTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    private readonly string _keyPrefix = $"t-{Guid.NewGuid():N}";

    [Fact]
    public async Task TryCommit_StoresModelAndCheckpoint()
    {
        using var host = await StartHost(_keyPrefix);
        var (store, repository) = Resolve(host);
        var widget = NewWidget("v1");

        var result = await store.TryCommit(widget, 5, null);

        result.ShouldBeOfType<CommitResult.Committed>();
        (await repository.GetById(widget.Id)).ShouldBeEquivalentTo(widget);
        (await repository.GetAll()).ShouldHaveSingleItem().ShouldBeEquivalentTo(widget);
        (await store.GetCheckpoint()).ShouldBe(5UL);
        var (model, checkpoint) = await store.ReadForUpdate(widget.Id);
        model.ShouldBeEquivalentTo(widget);
        checkpoint.ShouldBe(5UL);
        var (unknown, unknownCheckpoint) = await store.ReadForUpdate(Guid.NewGuid());
        unknown.ShouldBeNull();
        unknownCheckpoint.ShouldBe(5UL);
    }

    [Theory]
    [InlineData(4UL, false, 5UL)]
    [InlineData(null, false, 5UL)]
    [InlineData(5UL, true, null)]
    public async Task TryCommit_WhenCheckpointDiffers_WritesNothing(ulong? expected, bool deleteKey, ulong? stored)
    {
        using var host = await StartHost(_keyPrefix);
        var (store, repository) = Resolve(host);
        var widget = NewWidget("v1");
        (await store.TryCommit(widget, 5, null)).ShouldBeOfType<CommitResult.Committed>();
        await using var connection = await redis.ConnectAsync();
        var key = ReadModelKeys.For<Widget>(_keyPrefix);
        if (deleteKey)
        {
            await connection.GetDatabase().KeyDeleteAsync(key);
        }

        var result = await store.TryCommit(NewWidget("v2", widget.Id), 6, expected);

        result.ShouldBe(new CommitResult.Conflict(stored));
        if (deleteKey)
        {
            (await connection.GetDatabase().KeyExistsAsync(key)).ShouldBeFalse();
        }
        else
        {
            (await repository.GetById(widget.Id)).ShouldNotBeNull().Name.ShouldBe("v1");
            (await store.GetCheckpoint()).ShouldBe(5UL);
        }
    }

    [Fact]
    public async Task StoreCommandError_ThrowsAndWritesNothing()
    {
        using var host = await StartHost(_keyPrefix);
        var (store, _) = Resolve(host);
        var widget = NewWidget("v1");
        (await store.TryCommit(widget, 3, null)).ShouldBeOfType<CommitResult.Committed>();
        await using var connection = await redis.ConnectAsync();
        var key = ReadModelKeys.For<Widget>(_keyPrefix);
        await connection.GetDatabase().StringSetAsync(key, "x");

        await Should.ThrowAsync<RedisServerException>(() => store.TryCommit(widget, 4, 3));
        await Should.ThrowAsync<RedisServerException>(() => store.ReadForUpdate(widget.Id));

        ((string?)await connection.GetDatabase().StringGetAsync(key)).ShouldBe("x");
    }

    [Fact]
    public async Task GetById_Missing_ReturnsNull()
    {
        using var host = await StartHost(_keyPrefix);
        var (store, repository) = Resolve(host);
        (await store.TryCommit(NewWidget("v1"), 1, null)).ShouldBeOfType<CommitResult.Committed>();

        (await repository.GetById(Guid.NewGuid())).ShouldBeNull();
    }

    [Fact]
    public async Task GetAll_NeverReturnsTheCheckpointField()
    {
        using var host = await StartHost(_keyPrefix);
        var (store, repository) = Resolve(host);
        var first = NewWidget("w1");
        var second = NewWidget("w2");
        (await store.TryCommit(first, 1, null)).ShouldBeOfType<CommitResult.Committed>();
        (await store.TryCommit(second, 2, 1)).ShouldBeOfType<CommitResult.Committed>();
        await using var connection = await redis.ConnectAsync();
        (await connection.GetDatabase().HashLengthAsync(ReadModelKeys.For<Widget>(_keyPrefix))).ShouldBe(3);

        var all = await repository.GetAll();

        all.Count.ShouldBe(2);
        all.Single(w => w.Id == first.Id).ShouldBeEquivalentTo(first);
        all.Single(w => w.Id == second.Id).ShouldBeEquivalentTo(second);
    }

    [Fact]
    public async Task SameReadModelInTwoServices_DoesNotShareKeys()
    {
        using var hostA = await StartHost($"a-{Guid.NewGuid():N}");
        using var hostB = await StartHost($"b-{Guid.NewGuid():N}");
        var (storeA, repositoryA) = Resolve(hostA);
        var (storeB, repositoryB) = Resolve(hostB);
        var widgetA = NewWidget("a");
        var widgetB = NewWidget("b");

        (await storeA.TryCommit(widgetA, 1, null)).ShouldBeOfType<CommitResult.Committed>();

        (await repositoryB.GetAll()).ShouldBeEmpty();
        (await storeB.GetCheckpoint()).ShouldBeNull();

        (await storeB.TryCommit(widgetB, 7, null)).ShouldBeOfType<CommitResult.Committed>();

        (await repositoryA.GetAll()).ShouldHaveSingleItem().Id.ShouldBe(widgetA.Id);
        (await storeA.GetCheckpoint()).ShouldBe(1UL);
        (await repositoryB.GetAll()).ShouldHaveSingleItem().Id.ShouldBe(widgetB.Id);
    }

    [Fact]
    public async Task NestedReadModel_RoundTrips()
    {
        using var host = await StartHost(_keyPrefix);
        var (store, repository) = Resolve(host);
        var widget = new Widget
        {
            Id = Guid.NewGuid(),
            Name = "nested",
            Count = 3,
            Price = 4.35m,
            CreatedAt = new DateTimeOffset(2026, 12, 2, 10, 30, 15, 123, TimeSpan.FromHours(2)),
            Parts = [new WidgetPart { Name = "Espresso", Quantity = 2 }, new WidgetPart { Name = "Milk", Quantity = 1 }],
        };

        (await store.TryCommit(widget, 1, null)).ShouldBeOfType<CommitResult.Committed>();

        var stored = (await repository.GetById(widget.Id)).ShouldNotBeNull();
        stored.ShouldBeEquivalentTo(widget);
        stored.CreatedAt.Offset.ShouldBe(TimeSpan.FromHours(2));
        stored.Parts.Length.ShouldBe(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Admin")]
    [InlineData("a:b")]
    [InlineData("a b")]
    [InlineData("{a}")]
    public async Task InvalidKeyPrefix_StopsStartup(string? keyPrefix)
    {
        using var host = CreateHost(keyPrefix);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public void MissingRedisConnectionString_Throws()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ReadModels:KeyPrefix"] = _keyPrefix,
        });

        Should.Throw<InvalidOperationException>(() => builder.AddRedisReadModels("redis"));
    }

    private static Widget NewWidget(string name, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Name = name,
        Count = 1,
        Price = 2.5m,
        CreatedAt = DateTimeOffset.UtcNow,
        Parts = [new WidgetPart { Name = "part", Quantity = 1 }],
    };

    private static (RedisProjectionStore<Widget> Store, IReadModelRepository<Widget> Repository) Resolve(IHost host) =>
        (host.Services.GetRequiredService<RedisProjectionStore<Widget>>(),
         host.Services.GetRequiredService<IReadModelRepository<Widget>>());

    private async Task<IHost> StartHost(string keyPrefix)
    {
        var host = CreateHost(keyPrefix);
        await host.StartAsync();
        return host;
    }

    private IHost CreateHost(string? keyPrefix)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = redis.ConnectionString,
            ["ReadModels:KeyPrefix"] = keyPrefix,
        });
        builder.AddRedisReadModels("redis");
        return builder.Build();
    }
}

public sealed class Widget : AggregateReadModel
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
    public decimal Price { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public WidgetPart[] Parts { get; set; } = [];
}

public sealed class WidgetPart
{
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
}
