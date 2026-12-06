using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Talleres.Contratos;

public partial class ReservasDbContext {
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default) {
        var entidades = ChangeTracker.Entries<Entidad>().Select(e => e.Entity)
            .Where(e => e.EventosDominio.Count > 0).ToList();
        foreach (var entidad in entidades) {
            foreach (var evento in entidad.EventosDominio.OfType<ReservaConfirmada>()) {
                var r = evento.Reserva;
                var ahora = DateTime.UtcNow;
                Outbox.Add(new MensajeOutbox {
                    Id = Guid.NewGuid(),
                    Tipo = RegistroContratos.ReservaConfirmada,
                    Contenido = JsonSerializer.Serialize(new ReservaConfirmadaV1(r.Id, r.TallerId, r.Inicio, ahora)),
                    OcurridoEn = ahora
                });
            }
            entidad.LimpiarEventos();
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}

public sealed class MismoTallerRequirement : IAuthorizationRequirement;

public sealed class MismoTallerHandler : AuthorizationHandler<MismoTallerRequirement, Reserva> {
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MismoTallerRequirement requirement, Reserva reserva) {
        var tallerId = context.User.FindFirst("taller_id")?.Value;
        if (context.User.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(tallerId)
            && tallerId == reserva.TallerId) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class AutorizacionReservasExtensions {
    public static IServiceCollection AddAutorizacionReservas(this IServiceCollection services) {
        var autenticado = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(autenticado)
            .SetFallbackPolicy(autenticado)
            .AddPolicy("GestionaReserva", p => p.RequireAuthenticatedUser().AddRequirements(new MismoTallerRequirement()));
        return services.AddSingleton<IAuthorizationHandler, MismoTallerHandler>();
    }
}
