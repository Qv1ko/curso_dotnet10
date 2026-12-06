public record EmitirTarjetaCommand(string TarjetaId, decimal SaldoInicial) : ICommand;
public record CanjearTarjetaCommand(string TarjetaId, decimal Importe) : ICommand;

public class EmitirTarjetaHandler(IEventStore store) : ICommandHandler<EmitirTarjetaCommand> {
    public async Task HandleAsync(EmitirTarjetaCommand c, CancellationToken ct = default) {
        var tarjeta = new TarjetaRegalo(c.TarjetaId, c.SaldoInicial);
        await store.AppendAsync(c.TarjetaId, tarjeta.PendingEvents, 0);
    }
}

public class CanjearTarjetaHandler(IEventStore store) : ICommandHandler<CanjearTarjetaCommand> {
    public async Task HandleAsync(CanjearTarjetaCommand c, CancellationToken ct = default) {
        var historia = await store.LoadAsync(c.TarjetaId);
        if (historia.Count == 0) throw new KeyNotFoundException(c.TarjetaId);
        var tarjeta = TarjetaRegalo.FromHistory(c.TarjetaId, historia);
        tarjeta.Canjear(c.Importe);
        await store.AppendAsync(c.TarjetaId, tarjeta.PendingEvents, tarjeta.Version);
    }
}