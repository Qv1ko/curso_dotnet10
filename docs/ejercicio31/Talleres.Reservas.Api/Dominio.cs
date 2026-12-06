using Microsoft.EntityFrameworkCore;

public interface IEventoDominio;

public abstract class Entidad {
    private readonly List<IEventoDominio> _eventos = [];
    public IReadOnlyCollection<IEventoDominio> EventosDominio => _eventos;
    protected void AgregarEvento(IEventoDominio evento) => _eventos.Add(evento);
    public void LimpiarEventos() => _eventos.Clear();
}

public sealed record ReservaConfirmada(Reserva Reserva) : IEventoDominio;

public class Reserva : Entidad {
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string TallerId { get; private set; } = "";
    public DateTime Inicio { get; private set; }
    public bool Cancelada { get; private set; }

    public void Confirmar() => AgregarEvento(new ReservaConfirmada(this));
    public void Cancelar() => Cancelada = true;
}

public class MensajeOutbox {
    public Guid Id { get; set; }
    public string Tipo { get; set; } = "";
    public string Contenido { get; set; } = "";
    public DateTime OcurridoEn { get; set; }
    public DateTime? ProcesadoEn { get; set; }
}

public partial class ReservasDbContext(DbContextOptions<ReservasDbContext> options) : DbContext(options) {
    public DbSet<Reserva> Reservas => Set<Reserva>();
    public DbSet<MensajeOutbox> Outbox => Set<MensajeOutbox>();
}
