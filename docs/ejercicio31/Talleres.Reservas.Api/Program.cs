using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ReservasDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("reservasdb")));
builder.Services.AddAuthentication().AddJwtBearer();
builder.Services.AddAutorizacionReservas();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

app.MapPost("/api/v1/reservas/{id:guid}/cancelar", async (Guid id, ClaimsPrincipal user, IAuthorizationService autorizacion, ReservasDbContext db, CancellationToken ct) => {
        var reserva = await db.Reservas.FindAsync([id], ct);
        if (reserva is null) return Results.NotFound();

        var resultado = await autorizacion.AuthorizeAsync(user, reserva, "GestionaReserva");
        if (!resultado.Succeeded) return Results.Forbid();

        reserva.Cancelar();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    })
    .RequireAuthorization();

app.Run();
