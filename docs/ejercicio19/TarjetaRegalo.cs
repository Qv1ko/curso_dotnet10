public record TarjetaEmitidaEvent(decimal SaldoInicial) : DomainEvent;
public record SaldoCanjeadoEvent(decimal Importe) : DomainEvent;
public record TarjetaBloqueadaEvent(string Motivo) : DomainEvent;

public class TarjetaRegalo : EventSourcedAggregate {
    public decimal Saldo { get; private set; }
    public bool Bloqueada { get; private set; }

    private TarjetaRegalo() { }

    public TarjetaRegalo(string id, decimal saldoInicial) {
        if (saldoInicial <= 0)
            throw new ArgumentException("El saldo inicial debe ser mayor que cero.");
        Id = id;
        Raise(new TarjetaEmitidaEvent(saldoInicial));
    }

    public static TarjetaRegalo FromHistory(string id, IEnumerable<DomainEvent> historia) {
        var t = new TarjetaRegalo { Id = id };
        t.LoadFromHistory(historia);
        return t;
    }

    public void Canjear(decimal importe) {
        if (importe <= 0) throw new ArgumentException("El importe debe ser mayor que cero.");
        if (Bloqueada) throw new InvalidOperationException("La tarjeta está bloqueada.");
        if (importe > Saldo) throw new InvalidOperationException("Saldo insuficiente.");
        Raise(new SaldoCanjeadoEvent(importe));
    }

    public void Bloquear(string motivo) {
        if (Bloqueada) return;
        Raise(new TarjetaBloqueadaEvent(motivo));
    }

    protected override void ApplyEvent(DomainEvent e) {
        switch (e) {
            case TarjetaEmitidaEvent ev: Saldo = ev.SaldoInicial; break;
            case SaldoCanjeadoEvent ev: Saldo -= ev.Importe; break;
            case TarjetaBloqueadaEvent: Bloqueada = true; break;
        }
    }
}