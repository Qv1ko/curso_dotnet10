public record Horario(int Linea, int Parada, TimeOnly[] Pasos);

public interface IHorariosRepository
{
    Task<Horario?> ObtenerAsync(int linea, int parada, CancellationToken ct);
    Task GuardarAsync(Horario horario, CancellationToken ct);
}

// Simula una base de datos lenta (500 ms por consulta)
public class HorariosEnMemoria : IHorariosRepository
{
    private readonly Dictionary<(int, int), Horario> _datos = new()
    {
        [(7, 120)] = new(7, 120, [new(7, 5), new(7, 20), new(7, 35)])
    };

    public async Task<Horario?> ObtenerAsync(int linea, int parada, CancellationToken ct)
    {
        await Task.Delay(500, ct);
        lock (_datos) return _datos.GetValueOrDefault((linea, parada));
    }

    public Task GuardarAsync(Horario horario, CancellationToken ct)
    {
        lock (_datos) _datos[(horario.Linea, horario.Parada)] = horario;
        return Task.CompletedTask;
    }
}
