# Cliente resiliente para la API de tarifas de envío: resolución

## Tarea 1. Manejador de resiliencia estándar en `Program.cs`

```csharp
using Microsoft.Extensions.Http.Resilience;
using Polly;

builder.Services.AddHttpClient<TarifasClient>(client => {
    client.BaseAddress = new Uri("https://tarifas.transportes.internal/");
})
.AddStandardResilienceHandler(options => {
    options.RateLimiter.DefaultRateLimiterOptions.PermitLimit = 30;
    options.RateLimiter.DefaultRateLimiterOptions.QueueLimit = 0;

    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(12);
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(4);

    options.Retry.MaxRetryAttempts = 2;
    options.Retry.BackoffType = DelayBackoffType.Exponential;
    options.Retry.Delay = TimeSpan.FromMilliseconds(500);
    options.Retry.UseJitter = true;
    options.Retry.DisableForUnsafeHttpMethods();

    options.CircuitBreaker.FailureRatio = 0.4;
    options.CircuitBreaker.MinimumThroughput = 8;
    options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(20);
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(8);
});
```

La validación exige que `SamplingDuration` sea al menos el doble del timeout por intento (2 × 4 s = 8 s), y que `TotalRequestTimeout` sea mayor que `AttemptTimeout` (12 s > 4 s).

## Tarea 2. `GetTarifaAsync` devolviendo `decimal?`

```csharp
using System.Net.Http.Json;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;

public async Task<decimal?> GetTarifaAsync(string codigoPostal, CancellationToken ct = default) {
    try {
        var respuesta = await httpClient.GetFromJsonAsync<TarifaResponse>(
            $"api/tarifas/{Uri.EscapeDataString(codigoPostal)}", ct);
        return respuesta?.Importe;
    } catch (Exception ex) when (ex is HttpRequestException
        or BrokenCircuitException
        or TimeoutRejectedException
        or RateLimiterRejectedException) {
        logger.LogWarning(ex, "No se pudo obtener la tarifa para el código postal {CodigoPostal}", codigoPostal);
        return null;
    }
}
```

Solo se capturan las excepciones de la dependencia. La cancelación del llamante (`OperationCanceledException`) no coincide con el filtro, así que se propaga y no se convierte en `null`.

## Tarea 3. Endpoint `GET /envios/tarifa/{cp}`

```csharp
app.MapGet("/envios/tarifa/{cp}", async (string cp, TarifasClient tarifas, CancellationToken ct) => {
    var importe = await tarifas.GetTarifaAsync(cp, ct);

    return importe is { } valor
        ? Results.Ok(new { cp, importe = valor })
        : Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Tarifa no disponible");
});
```

## Tarea 4. Excepción recibida y momento

- **(a) Circuito abierto:** `BrokenCircuitException`, de inmediato, porque se rechaza sin llegar a llamar a la API y el reintento no la trata como transitoria.
- **(b) 30 llamadas en curso y llega otra:** `RateLimiterRejectedException`, de inmediato, porque la cola es 0 y el limitador de concurrencia es la capa más externa, así que no se reintenta.
- **(c) La API tarda 5 s en cada intento:** `TimeoutRejectedException` tras unos 12 s: el timeout por intento corta el primero a los 4 s y el segundo a ~8,5-9 s (con ~0,5 y ~1 s de espera entre intentos, con jitter), y el timeout total corta el tercer intento a los 12 s.
