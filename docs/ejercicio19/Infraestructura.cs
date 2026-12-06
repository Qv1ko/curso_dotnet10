public interface ICommand { }
public interface ICommandHandler<in T> where T : ICommand {
    Task HandleAsync(T command, CancellationToken ct = default);
}

public abstract record DomainEvent;

public class ConcurrencyException(string msg) : Exception(msg);

public abstract class EventSourcedAggregate {
    private readonly List<DomainEvent> _pendientes = new();
    public string Id { get; protected set; } = "";
    public int Version { get; private set; }
    public IReadOnlyList<DomainEvent> PendingEvents => _pendientes;

    protected void Raise(DomainEvent e) { ApplyEvent(e); _pendientes.Add(e); }
    protected void LoadFromHistory(IEnumerable<DomainEvent> historia) {
        foreach (var e in historia) { ApplyEvent(e); Version++; }
    }
    protected abstract void ApplyEvent(DomainEvent e);
}

public interface IEventStore {
    Task<IReadOnlyList<DomainEvent>> LoadAsync(string streamId);
    Task AppendAsync(string streamId, IEnumerable<DomainEvent> events, int expectedVersion);
}

public class InMemoryEventStore : IEventStore {
    private readonly Dictionary<string, List<DomainEvent>> _streams = new();
    private readonly object _lock = new();

    public InMemoryEventStore() {
        _streams["T1"] = new() { new TarjetaEmitidaEvent(50), new SaldoCanjeadoEvent(20) };
        _streams["T2"] = new() { new TarjetaEmitidaEvent(100), new TarjetaBloqueadaEvent("robo") };
    }

    public Task<IReadOnlyList<DomainEvent>> LoadAsync(string streamId) {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<DomainEvent>>(
                _streams.TryGetValue(streamId, out var l) ? l.ToList() : new List<DomainEvent>());
    }

    public Task AppendAsync(string streamId, IEnumerable<DomainEvent> events, int expectedVersion) {
        lock (_lock) {
            var actual = _streams.TryGetValue(streamId, out var l) ? l.Count : 0;
            if (actual != expectedVersion)
                throw new ConcurrencyException($"Esperada v{expectedVersion}, actual v{actual}");
            if (l is null) _streams[streamId] = l = new();
            l.AddRange(events);
        }
        return Task.CompletedTask;
    }
}