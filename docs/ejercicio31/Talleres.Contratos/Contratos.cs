namespace Talleres.Contratos;

public sealed record ReservaConfirmadaV1(Guid ReservaId, string TallerId, DateTime Inicio, DateTime OcurridoEn);

public static class RegistroContratos {
    public const string ReservaConfirmada = "reservas.reserva-confirmada.v1";

    private static readonly IReadOnlyDictionary<string, Type> Tipos = new Dictionary<string, Type> {
        [ReservaConfirmada] = typeof(ReservaConfirmadaV1)
    };

    public static Type? Resolver(string nombre) => Tipos.GetValueOrDefault(nombre);
}