var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IEventStore, InMemoryEventStore>();
builder.Services.AddScoped<ICommandHandler<EmitirTarjetaCommand>, EmitirTarjetaHandler>();
builder.Services.AddScoped<ICommandHandler<CanjearTarjetaCommand>, CanjearTarjetaHandler>();

var app = builder.Build();

app.MapPost("/tarjetas", (EmitirRequest r, ICommandHandler<EmitirTarjetaCommand> h) =>
    Ejecutar(() => h.HandleAsync(new(r.TarjetaId, r.SaldoInicial)),
             Results.Created($"/tarjetas/{r.TarjetaId}", null)));

app.MapPost("/tarjetas/{id}/canjes", (string id, CanjeRequest r, ICommandHandler<CanjearTarjetaCommand> h) =>
    Ejecutar(() => h.HandleAsync(new(id, r.Importe)), Results.NoContent()));

app.Run();

static async Task<IResult> Ejecutar(Func<Task> accion, IResult ok) {
    try { await accion(); return ok; }
    catch (KeyNotFoundException) { return Results.NotFound(); }
    catch (ConcurrencyException) { return Results.Conflict(); }
    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
    { return Results.BadRequest(ex.Message); }
}

record EmitirRequest(string TarjetaId, decimal SaldoInicial);
record CanjeRequest(decimal Importe);