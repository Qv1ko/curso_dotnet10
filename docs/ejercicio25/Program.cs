using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Hybrid;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IHorariosRepository, HorariosEnMemoria>();

builder.Services.AddStackExchangeRedisCache(o =>
    o.Configuration = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379");

builder.Services.AddHybridCache(o => o.DefaultEntryOptions = new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(15), LocalCacheExpiration = TimeSpan.FromMinutes(1) });

builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddFixedWindowLimiter("lectura", f =>
        { f.PermitLimit = 60; f.Window = TimeSpan.FromSeconds(10); f.QueueLimit = 0; });
    o.AddConcurrencyLimiter("escritura", c => { c.PermitLimit = 5; c.QueueLimit = 0; });
});

var app = builder.Build();
app.UseRateLimiter();

app.MapGet("/horarios/{linea:int}/{parada:int}", async (int linea, int parada, HybridCache cache, IHorariosRepository repo, CancellationToken ct) => {
    var horario = await cache.GetOrCreateAsync<Horario?>(
        $"horario:{linea}:{parada}",
        async token => await repo.ObtenerAsync(linea, parada, token),
        tags: ["horarios", $"linea:{linea}"],
        cancellationToken: ct);
    return horario is null ? Results.NotFound() : Results.Ok(horario);
}).RequireRateLimiting("lectura");

app.MapPut("/horarios/{linea:int}/{parada:int}", async (int linea, int parada, Horario horario, IHorariosRepository repo, HybridCache cache, CancellationToken ct) => {
    if (horario.Linea != linea || horario.Parada != parada) return Results.BadRequest();
    await repo.GuardarAsync(horario, ct);
    await cache.RemoveAsync($"horario:{linea}:{parada}", ct);
    return Results.NoContent();
}).RequireRateLimiting("escritura");

app.MapPost("/horarios/{linea:int}/invalidar", async (int linea, HybridCache cache, CancellationToken ct) => {
    await cache.RemoveByTagAsync($"linea:{linea}", ct);
    return Results.NoContent();
}).RequireRateLimiting("escritura");

app.Run();
