using NCafe.Core.Domain;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Projections;

internal sealed class ProjectionReplay<T> : IProjectionService<T> where T : ReadModel
{
    private readonly Dictionary<Guid, T> _models = [];
    private readonly Dictionary<Type, Action<byte[]>> _handlers = [];

    public IReadOnlyDictionary<Guid, T> Models => _models;
    public IReadOnlyCollection<Type> MappedEvents => _handlers.Keys;

    // Match EventStoreProjectionService's JSON round trip. Infrastructure owns Version.
    public void Apply(IEnumerable<Event> events)
    {
        foreach (var @event in events)
        {
            var eventType = @event.GetType();
            if (_handlers.TryGetValue(eventType, out var handler))
            {
                handler(JsonSerializer.SerializeToUtf8Bytes(@event, eventType));
            }
        }
    }

    public Task Run(CancellationToken cancellationToken) => throw new NotSupportedException();

    public void OnCreate<TEvent>(Func<TEvent, T> handler) where TEvent : Event =>
        _handlers.Add(typeof(TEvent), json =>
        {
            var model = handler(JsonSerializer.Deserialize<TEvent>(json));
            _models[model.Id] = model;
        });

    public void OnUpdate<TEvent>(GetModelId<TEvent> getId, ModelUpdate<TEvent, T> update) where TEvent : Event =>
        _handlers.Add(typeof(TEvent), json =>
        {
            var @event = JsonSerializer.Deserialize<TEvent>(json);
            update(@event, _models[getId(@event)]);
        });
}
