# Tema 13: Resiliencia, Escalabilidad y Gestión del Estado

## Índice

**Teoría**

1. [Fundamentos de escalabilidad horizontal y gestión del estado](#1-fundamentos-de-escalabilidad-horizontal-y-gestión-del-estado)
2. [Patrones de caché](#2-patrones-de-caché-para-la-optimización-y-desacoplamiento-de-bases-de-datos)
3. [Patrones de resiliencia y fallos en cascada](#3-patrones-clásicos-de-resiliencia-y-prevención-de-fallos-en-cascada)
4. [Tolerancia a fallos, picos de tráfico y DR](#4-tolerancia-a-fallos-picos-de-tráfico-y-recuperación-ante-desastres-dr)

**Laboratorios**

- [13.1 Patrones de resiliencia con Polly](#131-patrones-de-resiliencia-con-polly)
- [13.2 Degradación controlada (Fallback)](#132-degradación-controlada-fallback)
- [13.3 Worker y Health Checks](#133-worker-y-health-checks)

---

# Teoría

## 1. Fundamentos de escalabilidad horizontal y gestión del estado

### 1.1. El modelo de escalabilidad horizontal

La **escalabilidad** es la capacidad de un sistema para manejar una cantidad creciente de trabajo, o su potencial para ampliarse y acomodar ese crecimiento.

- **Escalabilidad vertical (Scale-Up):** añadir más recursos (CPU, RAM, discos) a un único servidor. Tiene límites físicos, los costes crecen de forma desproporcionada en la gama alta y el servidor es un punto único de fallo (SPOF).
- **Escalabilidad horizontal (Scale-Out):** añadir más instancias (nodos, contenedores o servidores). Un balanceador de carga distribuye el tráfico entre ellas. Es el modelo prevalente en arquitecturas cloud-native con .NET 10.

La escalabilidad horizontal es fundamental por tres motivos:

1. **Elasticidad:** el sistema crece o se reduce según la demanda, y en la nube solo se paga la infraestructura que se usa.
2. **Alta disponibilidad:** si una instancia falla, el balanceador redirige las peticiones a las sanas.
3. **Superación de límites de hardware:** la capacidad ya no depende de una sola máquina. El límite pasa a las dependencias compartidas (base de datos, caché, colas).

El factor más crítico para soportarla es **cómo gestiona el estado la aplicación**.

### 1.2. Servicios Stateful vs. Stateless

**Stateful (con estado):** retiene información del cliente o la sesión entre peticiones, por ejemplo un carrito en la RAM del servidor web.

- Obliga a enrutar al usuario siempre al mismo servidor (_Sticky Sessions_ o _Session Affinity_).
- Destruye la eficiencia del balanceo: un servidor puede sobrecargarse mientras otros están inactivos.
- Si el servidor se reinicia o falla, sus usuarios pierden el estado.

**Stateless (sin estado):** cada petición contiene la información necesaria y el servidor no guarda contexto local entre peticiones.

- El estado se externaliza a una base de datos o caché distribuida (p. ej. Redis).
- Cualquier instancia atiende cualquier petición, y basta un algoritmo simple como Round-Robin.
- Si una instancia falla, otra recupera el estado del almacén compartido.

### 1.3. Dónde ubicar el estado

Diseñar Stateless no elimina el estado: lo **reubica**.

| Ubicación             | Ejemplos                                   | Cuándo usarlo                                                                   | Cuándo evitarlo                               |
| --------------------- | ------------------------------------------ | ------------------------------------------------------------------------------- | --------------------------------------------- |
| **Cliente**           | JWT                                        | Estados pequeños, inmutables o firmados (identidad, permisos)                   | Estados grandes o datos sensibles             |
| **Caché distribuida** | Redis, Memcached                           | Estado transitorio, sesión, carritos temporales, cálculos costosos regenerables | Datos críticos que requieren durabilidad ACID |
| **Base de datos**     | SQL Server, PostgreSQL, MongoDB, Cosmos DB | Estado definitivo del negocio (pedidos, perfiles, transacciones)                | Datos temporales o de sesión                  |

### 1.4. Ejemplo: de Stateful a Stateless en .NET 10

#### Antipatrón: servicio Stateful

```csharp
// ESTE CÓDIGO ES UN ANTIPATRÓN PARA ESCALABILIDAD HORIZONTAL
using Microsoft.Extensions.Caching.Memory;

public class StatefulCartService(IMemoryCache memoryCache)
{
    public void AddItemToCart(string userId, string productId)
    {
        // El estado se guarda en la memoria RAM de ESTE servidor específico.
        // Si el balanceador envía la siguiente petición a otro servidor,
        // el carrito estará vacío.
        var cart = memoryCache.GetOrCreate(userId, entry => new List<string>())!;
        cart.Add(productId);
        memoryCache.Set(userId, cart);
    }

    public List<string> GetCart(string userId)
    {
        return memoryCache.TryGetValue(userId, out List<string>? cart) && cart is not null
            ? cart
            : [];
    }
}
```

#### Solución: servicio Stateless con Redis

```csharp
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

// El servicio es Stateless. Cualquier instancia puede procesar la petición.
public class StatelessCartService(IDistributedCache distributedCache)
{
    public async Task AddItemToCartAsync(string userId, string productId,
        CancellationToken cancellationToken = default)
    {
        var cart = await GetCartAsync(userId, cancellationToken);
        cart.Add(productId);

        var options = new DistributedCacheEntryOptions
        {
            // El carrito expira si no hay actividad en 2 horas
            SlidingExpiration = TimeSpan.FromHours(2)
        };

        var serializedCart = JsonSerializer.SerializeToUtf8Bytes(cart);

        // El estado se externaliza a Redis (o SQL Server, según la configuración)
        await distributedCache.SetAsync(userId, serializedCart, options, cancellationToken);
    }

    public async Task<List<string>> GetCartAsync(string userId,
        CancellationToken cancellationToken = default)
    {
        var serializedCart = await distributedCache.GetAsync(userId, cancellationToken);

        if (serializedCart is null || serializedCart.Length == 0)
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<string>>(serializedCart) ?? [];
    }
}
```

Para Redis se usa el paquete `Microsoft.Extensions.Caching.StackExchangeRedis`. En local basta un contenedor y la cadena de conexión `localhost:6379`:

```bash
dotnet add package Microsoft.Extensions.Caching.StackExchangeRedis
docker run -d -p 6379:6379 redis
```

```csharp
// En Program.cs
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration.GetConnectionString("RedisConnection");
    options.InstanceName = "ECommerceApp_";
});

builder.Services.AddScoped<StatelessCartService>();
```

Ahora se pueden desplegar tantas instancias como se necesiten sin sesiones persistentes.

> **Dos matices:**
>
> - `AddItemToCartAsync` sigue el esquema leer-modificar-escribir: dos peticiones simultáneas del mismo usuario en instancias distintas pueden pisarse. Si importa, usa operaciones atómicas o control de concurrencia.
> - `AddDistributedMemoryCache()`, útil en desarrollo, guarda los datos en la memoria del proceso y **no** comparte estado entre instancias.

---

## 2. Patrones de caché para la optimización y desacoplamiento de bases de datos

### 2.1. El cuello de botella en la persistencia

Escalar el cómputo es sencillo una vez externalizado el estado, pero entonces la **base de datos** se convierte en el cuello de botella. Escalar horizontalmente una base relacional es difícil por las propiedades ACID. Existen el _Sharding_ y las _Read Replicas_, pero lo más eficiente y económico es **evitar que las peticiones lleguen a ella**.

Una **caché** es una capa de almacenamiento rápido para un subconjunto de datos, normalmente transitorios. En backend no solo reduce la latencia: alivia la base de datos para que se dedique a las escrituras críticas.

### 2.2. Cache-Aside (carga perezosa)

También llamado _Lazy Loading_, es el más común y versátil en .NET. La aplicación gestiona explícitamente la caché y la base de datos; la caché no habla con la base de datos.

1. La aplicación busca el dato en la caché.
2. Si está (_Cache Hit_), lo devuelve.
3. Si no está (_Cache Miss_), consulta la base de datos.
4. Guarda el dato en la caché y lo devuelve.

**Beneficios**

- Solo se cachean los datos que se solicitan.
- Si la caché se cae, el sistema puede seguir (más lento) contra la base de datos, siempre que esta soporte la carga.

**Inconvenientes**

- **Datos obsoletos (Stale Data):** se mitiga con TTL adecuados o invalidando la entrada al actualizar.
- **Penalización en el primer acceso:** se suma la latencia del fallo de caché y la de la base de datos.

### 2.3. Write-Through y Write-Behind

**Write-Through:** la aplicación escribe solo en la caché, y el proveedor de caché escribe de forma **síncrona** en la base de datos antes de confirmar. `IDistributedCache` y `HybridCache` no lo ofrecen, así que en .NET suele implementarse con una capa propia (un repositorio que encapsula ambas).

- Ventaja: caché y base de datos se actualizan en la misma operación.
- Desventaja: más latencia de escritura y caché llena de datos que quizá nadie lea.

**Invalidación en Cache-Aside:** la aplicación escribe en la base de datos y después elimina la entrada (`RemoveAsync`). Borrar es preferible a reescribir, porque evita dejar un valor calculado por otra petición concurrente con datos anteriores.

**Write-Behind (Write-Back):** la aplicación escribe solo en la caché y responde de inmediato. Un proceso en segundo plano persiste los datos más tarde.

- Ventaja: rendimiento de escritura extremo y absorción de picos.
- Desventaja: riesgo de pérdida de datos si cae la caché antes de sincronizar. Requiere cachés altamente disponibles y persistentes.

### 2.4. Ejemplo: Cache-Aside con `IDistributedCache`

Un catálogo de productos es un caso ideal: se lee mucho y se modifica poco.

```csharp
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

public class ProductCatalogService(
    IDistributedCache cache,
    IProductRepository repository,
    ILogger<ProductCatalogService> logger)
{
    public async Task<ProductDto?> GetProductDetailsAsync(int productId,
        CancellationToken cancellationToken = default)
    {
        string cacheKey = $"product_details_{productId}";

        // PASO 1: Intentar obtener de la caché
        var cachedData = await cache.GetAsync(cacheKey, cancellationToken);
        if (cachedData is not null)
        {
            logger.LogInformation("Cache Hit para el producto {ProductId}", productId);
            return JsonSerializer.Deserialize<ProductDto>(cachedData);
        }

        logger.LogInformation(
            "Cache Miss para el producto {ProductId}. Consultando Base de Datos.", productId);

        // PASO 2: Si no está en caché, consultar la base de datos
        var product = await repository.GetByIdAsync(productId, cancellationToken);
        if (product is null)
        {
            return null;
        }

        // PASO 3: Guardar en caché para futuras peticiones
        var cacheOptions = new DistributedCacheEntryOptions
        {
            // Se borra a los 30 minutos sin importar su uso
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30),
            // Se borra si nadie lo consulta en 10 minutos
            SlidingExpiration = TimeSpan.FromMinutes(10)
        };

        var serializedProduct = JsonSerializer.SerializeToUtf8Bytes(product);
        await cache.SetAsync(cacheKey, serializedProduct, cacheOptions, cancellationToken);

        // PASO 4: Devolver el dato al cliente
        return product;
    }

    // Escritura: primero la base de datos y después se invalida la entrada
    public async Task UpdatePriceAsync(int productId, decimal newPrice,
        CancellationToken cancellationToken = default)
    {
        await repository.UpdatePriceAsync(productId, newPrice, cancellationToken);
        await cache.RemoveAsync($"product_details_{productId}", cancellationToken);
    }
}

public interface IProductRepository
{
    Task<ProductDto?> GetByIdAsync(int productId, CancellationToken cancellationToken);
    Task UpdatePriceAsync(int productId, decimal newPrice, CancellationToken cancellationToken);
}

public record ProductDto(int Id, string Name, decimal Price);
```

Combinar ambas expiraciones es una buena práctica: la **deslizante** libera memoria de lo que nadie consulta y la **absoluta** garantiza el refresco al menos cada 30 minutos.

> **Punto débil (Cache Stampede):** si expira una entrada muy consultada, todas las peticiones simultáneas fallan a la vez y lanzan la misma consulta. `IDistributedCache` no lo evita.

### 2.5. HybridCache: protección contra estampidas

`HybridCache` (paquete `Microsoft.Extensions.Caching.Hybrid`, estable desde la época de .NET 9) implementa Cache-Aside con una API más sencilla:

- **Dos niveles:** memoria del proceso (L1) y, si hay un `IDistributedCache` registrado, caché distribuida (L2).
- **Protección contra estampidas:** por clave, solo una petición ejecuta la _factory_ y las demás esperan. La coordinación es **por instancia**.
- **Serialización incluida:** `System.Text.Json` por defecto.
- **Etiquetas (tags):** permiten invalidar grupos de entradas.

```csharp
using Microsoft.Extensions.Caching.Hybrid;

builder.Services.AddStackExchangeRedisCache(options =>
    options.Configuration = builder.Configuration.GetConnectionString("RedisConnection"));

builder.Services.AddHybridCache(options =>
{
    options.DefaultEntryOptions = new HybridCacheEntryOptions
    {
        Expiration = TimeSpan.FromMinutes(30),          // vida en L2 (distribuida)
        LocalCacheExpiration = TimeSpan.FromMinutes(5)  // vida en L1 (cada instancia)
    };
});
```

```csharp
using Microsoft.Extensions.Caching.Hybrid;

public class HybridProductCatalogService(HybridCache cache, IProductRepository repository)
{
    private static readonly string[] Tags = ["catalogo"];

    public async Task<ProductDto?> GetProductDetailsAsync(int productId,
        CancellationToken cancellationToken = default)
    {
        return await cache.GetOrCreateAsync(
            $"product_details_{productId}",                                   // clave
            async cancel => await repository.GetByIdAsync(productId, cancel), // factory
            new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(10) },
            Tags,
            cancellationToken);
    }

    public async Task UpdatePriceAsync(int productId, decimal newPrice,
        CancellationToken cancellationToken = default)
    {
        await repository.UpdatePriceAsync(productId, newPrice, cancellationToken);
        await cache.RemoveAsync($"product_details_{productId}", cancellationToken);
    }

    // Invalida todas las entradas con la etiqueta "catalogo"
    public ValueTask InvalidateCatalogAsync(CancellationToken cancellationToken = default)
        => cache.RemoveByTagAsync("catalogo", cancellationToken);
}
```

**Reglas de uso**

- `GetOrCreateAsync(clave, factory, opciones, etiquetas, token)` devuelve el valor cacheado o ejecuta la _factory_ y lo guarda en ambos niveles. Opciones y etiquetas son opcionales (sin opciones se aplican las `DefaultEntryOptions`). `SetAsync(clave, valor)` guarda sin leer antes.
- `RemoveAsync(clave)` borra el L1 de la instancia actual y el L2. Las demás instancias pueden servir el valor antiguo hasta que venza su `LocalCacheExpiration`; por eso se configura más corta.
- `RemoveByTagAsync(etiqueta)` es una invalidación **lógica**: las entradas anteriores con esa etiqueta se tratan como _Cache Miss_.
- Las claves se construyen con identificadores internos, nunca con texto libre del usuario.

---

## 3. Patrones clásicos de resiliencia y prevención de fallos en cascada

### 3.1. Anatomía de un fallo en cascada

Ejemplo: el Servicio A llama a B (facturación), que consulta C (base de datos). Si las consultas de C pasan de 10 ms a 30 s:

- B retiene conexiones del pool, peticiones HTTP abiertas y memoria. Con `async`/`await` no se bloquean hilos, pero los recursos siguen retenidos.
- Las peticiones se acumulan, el pool se agota y B deja de responder en un plazo útil.
- A sufre lo mismo esperando a B, y la aplicación entera cae de cara al usuario.

Si además se bloquea de forma síncrona (`.Result`, `.Wait()`), se agota el Thread Pool y el colapso llega antes. Hay que **diseñar asumiendo que las dependencias van a fallar**.

### 3.2. Retry y Exponential Backoff

**Retry** reintenta una operación asumiendo que el error es transitorio (microcorte, reinicio de un contenedor, bloqueo temporal).

- Un reintento inmediato en bucle puede ser un DDoS autoinfligido.
- **Backoff exponencial:** esperas crecientes (1 s, 2 s, 4 s, 8 s).
- **Jitter:** aleatoriedad (p. ej. entre 1,5 y 2,5 s) para que las instancias no reintenten todas a la vez (_Thundering Herd_).

### 3.3. Circuit Breaker

Ante fallos **sostenidos**, reintentar es contraproducente. El Circuit Breaker actúa como un interruptor eléctrico con tres estados:

1. **Closed:** las peticiones fluyen y se cuentan los fallos. Si superan el umbral (ej. 50 % en 10 s), pasa a _Open_.
2. **Open:** las peticiones fallan al instante (_Fail Fast_, `BrokenCircuitException` en Polly) sin llamada de red, durante un tiempo determinado.
3. **Half-Open:** pasado ese tiempo, deja pasar unas pocas peticiones de prueba. Si tienen éxito vuelve a _Closed_; si fallan, a _Open_.

### 3.4. Bulkhead, Timeout y Fallback

**Bulkhead (mamparo):** límite de concurrencia por dependencia, para que una lenta no afecte a las demás. Polly v8 no tiene una estrategia con ese nombre: se usa `AddConcurrencyLimiter` (paquete `Polly.RateLimiting`), con `PermitLimit` y opcionalmente `QueueLimit`. Al superarse lanza `RateLimiterRejectedException`.

**Timeout:** ninguna llamada de red debe durar indefinidamente. En Polly se lanza `TimeoutRejectedException` (espacio de nombres `Polly.Timeout`).

**Fallback:** respuesta alternativa cuando la operación falla, p. ej. una lista estática de los más vendidos si caen las recomendaciones.

### 3.5. Ejemplo: `Microsoft.Extensions.Resilience`

En .NET 10 la resiliencia se configura con `Microsoft.Extensions.Resilience` y `Microsoft.Extensions.Http.Resilience`, sobre Polly v8.

```bash
dotnet add package Microsoft.Extensions.Http.Resilience
```

El paquete arrastra `Microsoft.Extensions.Resilience`, `Polly.Core`, `Polly.Extensions` y `Polly.RateLimiting`.

#### Manejador estándar (`AddStandardResilienceHandler`)

Encadena cinco estrategias, de la más externa a la más interna:

| Orden | Estrategia                     | Propiedad             | Valores por defecto                                             |
| ----- | ------------------------------ | --------------------- | --------------------------------------------------------------- |
| 1     | Limitador de concurrencia      | `RateLimiter`         | 1000 simultáneas, cola 0                                        |
| 2     | Timeout total (con reintentos) | `TotalRequestTimeout` | 30 s                                                            |
| 3     | Reintento                      | `Retry`               | 3, exponencial, jitter, base 2 s                                |
| 4     | Circuit Breaker                | `CircuitBreaker`      | 10 % de fallos, mín. 100 peticiones, ventana 30 s, apertura 5 s |
| 5     | Timeout por intento            | `AttemptTimeout`      | 10 s                                                            |

- Se consideran fallo: HTTP 5xx, 408, 429, `HttpRequestException` y `TimeoutRejectedException`.
- Por defecto **se reintentan todos los métodos HTTP**. Para no repetir operaciones que modifican datos: `options.Retry.DisableForUnsafeHttpMethods()` (desactiva POST, PATCH, PUT, DELETE y CONNECT; requiere `using Microsoft.Extensions.Http.Resilience;`).
- Las opciones incoherentes lanzan `OptionsValidationException`. Reglas habituales:
  - `TotalRequestTimeout.Timeout` mayor que `AttemptTimeout.Timeout`.
  - `CircuitBreaker.SamplingDuration` al menos el doble de `AttemptTimeout.Timeout`.

#### Ejemplo completo

```csharp
using Polly;                  // DelayBackoffType
using Polly.CircuitBreaker;   // BrokenCircuitException
using Polly.RateLimiting;     // RateLimiterRejectedException
using Polly.Timeout;          // TimeoutRejectedException

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient<InventoryClient>(client =>
{
    client.BaseAddress = new Uri("https://api.inventory.internal/");
})
.AddStandardResilienceHandler(options =>
{
    // 1. Bulkhead: máximo 50 llamadas simultáneas, sin cola
    options.RateLimiter.DefaultRateLimiterOptions.PermitLimit = 50;
    options.RateLimiter.DefaultRateLimiterOptions.QueueLimit = 0;

    // 2. Timeout total (todos los intentos incluidos)
    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);

    // 3. Retry exponencial con jitter (1 s, 2 s, 4 s aprox.)
    options.Retry.MaxRetryAttempts = 3;
    options.Retry.BackoffType = DelayBackoffType.Exponential;
    options.Retry.Delay = TimeSpan.FromSeconds(1);
    options.Retry.UseJitter = true;

    // 4. Circuit Breaker
    options.CircuitBreaker.FailureRatio = 0.5;
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(10); // >= 2 x 3 s
    options.CircuitBreaker.MinimumThroughput = 5;
    options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);

    // 5. Timeout de cada intento
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
});

var app = builder.Build();

app.MapGet("/productos/{id}/stock", async (string id, InventoryClient client, CancellationToken ct)
    => await client.GetStockAsync(id, ct) is int stock
        ? Results.Ok(new { id, stock })
        : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Disponibilidad no disponible en este momento"));

app.Run();

// El cliente no contiene lógica de reintentos: la aplica el manejador.
public class InventoryClient(HttpClient httpClient, ILogger<InventoryClient> logger)
{
    // Devuelve null cuando el stock no se puede conocer (Fallback)
    public async Task<int?> GetStockAsync(string productId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await httpClient.GetFromJsonAsync<StockResponse>(
                $"api/stock/{Uri.EscapeDataString(productId)}",
                cancellationToken);
            return response?.Quantity;
        }
        catch (Exception ex) when (ex is HttpRequestException
                                      or BrokenCircuitException
                                      or TimeoutRejectedException
                                      or RateLimiterRejectedException)
        {
            logger.LogWarning(ex,
                "Stock no disponible para {ProductId} tras aplicar la resiliencia", productId);
            return null;
        }
    }
}

public record StockResponse(int Quantity);
```

**Puntos clave**

- **Qué recibe el código cuando todo falla:**
  - Reintentos agotados: la última `HttpRequestException`.
  - Un intento que supera `AttemptTimeout` se reintenta; si se alcanza `TotalRequestTimeout`, `TimeoutRejectedException`.
  - Circuito abierto: `BrokenCircuitException` al instante.
  - `PermitLimit` alcanzado y cola 0: `RateLimiterRejectedException` al instante.
- **No capturar `Exception` sin filtro:** convertiría la cancelación del llamante (`OperationCanceledException`) en un resultado normal.
- **El Fallback no debe inventar datos de negocio:** un stock 0 mostraría "agotado" sin saberlo. Se devuelve `null` y el endpoint responde 503 con Problem Details.

---

## 4. Tolerancia a fallos, picos de tráfico y recuperación ante desastres (DR)

### 4.1. Absorción de picos de tráfico

**Auto-scaling:** reglas basadas en métricas (ej. CPU > 70 % durante 3 minutos, añadir 2 instancias). En Kubernetes, el _HorizontalPodAutoscaler_ (HPA) ajusta réplicas por CPU o memoria, y **KEDA** (CNCF) escala según eventos externos, como mensajes en RabbitMQ o Azure Service Bus. Los manifiestos se tratan en el Tema 14.

**Queue-based Load Leveling:** como el auto-escalado no es instantáneo, la API valida la petición, envía un mensaje a una cola y responde **202 Accepted**. Los _Workers_ procesan a su ritmo: la cola crece, pero el sistema no colapsa. (La mensajería se detalla en el Tema 7.)

#### Rate Limiting en la entrada

Es preferible rechazar rápido parte de las peticiones que degradarlas todas. ASP.NET Core incluye el middleware `Microsoft.AspNetCore.RateLimiting`:

| Método                    | Algoritmo                            | Uso típico                             |
| ------------------------- | ------------------------------------ | -------------------------------------- |
| `AddFixedWindowLimiter`   | N peticiones por ventana fija        | Cuotas simples por endpoint            |
| `AddSlidingWindowLimiter` | Ventana deslizante en segmentos      | Evitar ráfagas en el cambio de ventana |
| `AddTokenBucketLimiter`   | Cubo de fichas repuesto a ritmo fijo | Ráfagas cortas controladas             |
| `AddConcurrencyLimiter`   | N peticiones en curso                | Proteger operaciones costosas          |

```csharp
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

builder.Services.AddRateLimiter(options =>
{
    // Por defecto el rechazo es 503; 429 pide al cliente que reduzca el ritmo
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddFixedWindowLimiter("consultas", limiter =>
    {
        limiter.PermitLimit = 100;                  // 100 peticiones...
        limiter.Window = TimeSpan.FromSeconds(10);  // ...cada 10 segundos
        limiter.QueueLimit = 0;                     // sin cola
    });

    options.AddConcurrencyLimiter("pedidos", limiter =>
    {
        limiter.PermitLimit = 20;   // 20 pedidos en curso
        limiter.QueueLimit = 10;    // 10 más esperan turno
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

var app = builder.Build();
app.UseRateLimiter();

app.MapGet("/catalogo", () => Results.Ok()).RequireRateLimiting("consultas");
app.MapPost("/pedidos", () => Results.Accepted()).RequireRateLimiting("pedidos");
```

- `UseRateLimiter()` va después del enrutamiento (en minimal APIs se añade implícitamente al principio).
- Las políticas se desactivan en un endpoint con `DisableRateLimiting()`.
- Limitan **por instancia**: el límite efectivo se multiplica por el número de réplicas.

### 4.2. Sistemas tolerantes a fallos

La **resiliencia** se centra en recuperarse de los fallos; la **tolerancia a fallos** busca que sean invisibles para el usuario. Su principio es la **redundancia** y la eliminación de SPOF.

- **Activo-Activo:** varias instancias comparten la carga. Es el estándar en microservicios Stateless.
- **Activo-Pasivo:** una principal y una secundaria sincronizada que asume el tráfico mediante _Failover_. Común en bases relacionales.

En la nube, la redundancia debe extenderse a varias **zonas de disponibilidad** (centros de datos separados dentro de una región).

### 4.3. Recuperación ante desastres: RTO y RPO

El **DR** se ocupa de eventos que destruyen una región entera (desastres naturales, ciberataques, errores críticos).

| Métrica                          | Pregunta                                     | Ejemplos                                                                                                                                           |
| -------------------------------- | -------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| **RTO** (tiempo de recuperación) | ¿Cuánto tardaremos en volver a estar online? | _Horas:_ IaC automatizada en una región secundaria. _Segundos:_ Activo-Activo multi-región con balanceo global (ej. Azure Front Door), muy costoso |
| **RPO** (punto de recuperación)  | ¿Cuántos datos estamos dispuestos a perder?  | _24 h:_ backups nocturnos en otra región. _Cero:_ replicación síncrona, con latencia en cada escritura                                             |

El equilibrio entre RTO, RPO y coste es una decisión estratégica clave.

### 4.4. Ejemplo: degradación elegante (Graceful Degradation)

Ante la caída de un componente **no crítico**, el sistema sigue funcionando con una experiencia reducida. En un e-commerce, el catálogo es crítico y las recomendaciones con IA no.

Se usa un pipeline con nombre (`AddResiliencePipeline`), genérico sobre el resultado, que permite aplicar el Fallback también según el valor devuelto.

```csharp
using Polly;
using Polly.Fallback;
using Polly.Registry; // ResiliencePipelineProvider<string>
using Polly.Timeout;  // TimeoutRejectedException

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient<RecommendationService>(client =>
{
    client.BaseAddress = new Uri("https://api.recommendations.internal/");
});

builder.Services.AddResiliencePipeline<string, List<ProductDto>>("RecommendationsPipeline",
    pipelineBuilder =>
{
    // 1. Fallback: se añade primero para que sea la capa más externa
    pipelineBuilder.AddFallback(new FallbackStrategyOptions<List<ProductDto>>
    {
        // Solo fallos de la dependencia o resultado vacío; nunca la cancelación del llamante
        ShouldHandle = new PredicateBuilder<List<ProductDto>>()
            .Handle<HttpRequestException>()
            .Handle<TimeoutRejectedException>()
            .HandleResult(result => result is null || result.Count == 0),

        // Lista genérica precalculada
        FallbackAction = args =>
        {
            var genericRecommendations = new List<ProductDto>
            {
                new(1, "Producto Estrella 1", 19.99m),
                new(2, "Producto Estrella 2", 29.99m)
            };
            return Outcome.FromResultAsValueTask(genericRecommendations);
        },

        // Observabilidad
        OnFallback = args =>
        {
            Console.WriteLine("Servicio de recomendaciones no disponible. Aplicando Fallback.");
            return default;
        }
    });

    // 2. Timeout estricto de 2 segundos
    pipelineBuilder.AddTimeout(TimeSpan.FromSeconds(2));
});

var app = builder.Build();

app.MapGet("/recomendaciones/{userId}", (string userId, RecommendationService service,
        CancellationToken ct)
    => service.GetPersonalizedRecommendationsAsync(userId, ct));

app.Run();

public class RecommendationService(
    HttpClient httpClient,
    ResiliencePipelineProvider<string> pipelineProvider)
{
    public async Task<List<ProductDto>> GetPersonalizedRecommendationsAsync(string userId,
        CancellationToken ct)
    {
        var pipeline = pipelineProvider.GetPipeline<List<ProductDto>>("RecommendationsPipeline");

        // El token "token" lo cancela el Timeout
        return await pipeline.ExecuteAsync(async token =>
        {
            var response = await httpClient.GetFromJsonAsync<List<ProductDto>>(
                $"api/recommendations?user={Uri.EscapeDataString(userId)}",
                token);
            return response ?? [];
        }, ct);
    }
}

// ProductDto es el mismo record del apartado 2.4
```

Si el servicio de IA tarda 5 s, el Timeout cancela a los 2 s y el Fallback devuelve los "Productos Estrella". La cancelación del usuario no está en `ShouldHandle` y se propaga, que es lo correcto.

---

# Laboratorios

**Bloque 13: Escalabilidad y Resiliencia**

## 13.1 Patrones de resiliencia con Polly

**Duración:** 15 min | **Nivel:** Intermedio-Avanzado

**Objetivo:** proteger la aplicación de "la muerte por éxito" y de fallos en cascada cuando un servicio dependiente (Billing) deja de responder.

### Conceptos clave

1. **Fallos transitorios:** errores temporales que se curan solos (microcorte, reinicio, timeout puntual). Solución: **Retry**.
2. **Fallos persistentes:** el destino está caído o saturado y seguir insistiendo lo empeora. Solución: **Circuit Breaker**.
3. **Backoff exponencial:** esperar 2 s, 4 s, 8 s... para dar "aire" al servicio caído.

### Laboratorio: configuración en el pipeline

Polly se integra en `HttpClientFactory`. Las políticas son capas de cebolla: **la primera que se añade es la más externa**.

`Program.cs`

```csharp
builder.Services.AddHttpClient<IBillingService, HttpBillingService>(...)
    // --- CAPA EXTERNA: RETRY ---
    // Atrapa errores 5xx o de red y reintenta 3 veces esperando 2^n segundos.
    .AddTransientHttpErrorPolicy(builder =>
        builder.WaitAndRetryAsync(3, retryAttempt =>
            TimeSpan.FromSeconds(Math.Pow(2, retryAttempt))))
    // --- CAPA INTERNA: CIRCUIT BREAKER ---
    // Si detecta 2 fallos seguidos, "corta los cables" 15 s.
    .AddTransientHttpErrorPolicy(builder =>
        builder.CircuitBreakerAsync(
            handledEventsAllowedBeforeBreaking: 2,
            durationOfBreak: TimeSpan.FromSeconds(15),
            onBreak: (result, time) =>
            {
                // Log rojo cuando salta el fusible
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($" CIRCUITO ABIERTO: Pausa de {time.TotalSeconds}s.");
                Console.ResetColor();
            },
            onReset: () =>
            {
                // Log verde cuando se arregla
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine(" CIRCUITO CERRADO: Servicio recuperado.");
                Console.ResetColor();
            }
        ));
```

### ¿Por qué este orden?

El registro es **Retry → Circuit Breaker**, es decir, el Retry envuelve al Circuit Breaker.

1. Flujo normal: código → Retry → Circuit Breaker → red.
2. Si falla la red (500): el Circuit Breaker cuenta el fallo y devuelve el error al Retry, que espera 2 s y vuelve a llamar.
3. Si falla muchas veces: el circuito se abre y las llamadas fallan al instante con `BrokenCircuitException`. El Retry topa con ese muro y el servicio externo queda protegido.

### Checklist de verificación

- [ ] **Billing apagado:** el microservicio de facturación no está corriendo.
- [ ] **Petición 1:** `POST /pay`. Verás esperas (Retry) y finalmente el error.
- [ ] **Petición 2:** `POST /pay`. Verás "CIRCUITO ABIERTO".
- [ ] **Petición 3 (inmediata):** falla al instante, sin esperar 2 s.
- [ ] **Petición 4 (tras 15 s):** verás "CIRCUITO CERRADO" y volverá a intentar conectar.

---

## 13.2 Degradación controlada (Fallback)

**Duración:** 20 min | **Nivel:** Avanzado

**Objetivo:** implementar resiliencia funcional y evitar que un fallo técnico (API de facturación caída) se convierta en un fallo de negocio. Si no podemos cobrar ahora, guardamos el "intento" y lo procesamos luego.

### Conceptos clave

1. **Fallback (Plan B):** ruta alternativa cuando la principal falla. Si falla el cobro, se guarda en "Pagos Pendientes".
2. **Degradación controlada:** el sistema sigue funcionando aunque fallen algunas piezas. Es mejor un servicio lento o parcial que un error 500.
3. **`BrokenCircuitException`:** la excepción de Polly con el circuito abierto. Permite distinguir un error desconocido (bug) de un sistema de pagos caído.

### Laboratorio: implementación del Fallback

#### 1. La entidad `PendingPayment`

Un "buzón" en la base de datos para lo que no se pudo entregar.

`B2BOrders.Infrastructure/Orders/OrdersDbContext.cs`

```csharp
public DbSet<PendingPayment> PendingPayments { get; set; }
```

#### 2. El manejador resiliente (`PayOrderHandler`)

`PayOrderHandler.cs`

```csharp
using Polly.CircuitBreaker; // Importante
// ...

try
{
    // Intento de pago normal...
    var result = await _billingService.CreatePaymentAsync(...);
}
catch (BrokenCircuitException) // Solo salta si Polly ha abierto el circuito
{
    // FALLBACK: el sistema externo está roto.
    // Guardamos la intención para procesarla luego (Worker Service).
    await _pendingPaymentRepository.AddAsync(new PendingPayment
    {
        OrderId = order.Id,
        Amount = order.TotalAmount.Amount,
        ErrorReason = "Circuit Breaker Open"
    });

    // "Engañamos" al sistema devolviendo true (éxito aparente).
    // El usuario ve "Pedido Procesando"; sabemos que está pendiente.
    return true;
}
```

### Resolución de problemas

| Error / síntoma                                                 | Causa                                                                           | Solución                                                                                       |
| --------------------------------------------------------------- | ------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- |
| `CS0246: The type or namespace name 'Polly' could not be found` | Se usa `BrokenCircuitException` en Aplicación, pero Polly solo estaba en la API | `dotnet add B2BOrders.Application package Polly`                                               |
| El Fallback no salta                                            | El circuito no se abrió: Polly necesita N fallos antes                          | Lanzar 3 o 4 peticiones fallidas hasta ver "CIRCUITO ABIERTO"; la siguiente activa el fallback |
| `PendingPayments` no se guarda                                  | Falta registrar el repositorio                                                  | `builder.Services.AddScoped<IPendingPaymentRepository, EfPendingPaymentRepository>();`         |

### Checklist final

- [ ] **Billing OFF:** apaga el microservicio de facturación.
- [ ] **Disparar circuito:** lanza `POST /pay` hasta ver "CIRCUITO ABIERTO".
- [ ] **Prueba Fallback:** con el circuito abierto, lanza una nueva petición.
  - API: 200 OK (no explota).
  - Consola: `[FALLBACK] Guardando pago pendiente...`
  - Base de datos: nueva fila en `PendingPayments`.
  - Pedido: el estado no cambia a "Paid" (o queda en estado intermedio).

---

## 13.3 Worker y Health Checks

**Duración:** 20 min | **Nivel:** Avanzado

**Objetivo:** crear un sistema de autocuración. Un Worker reintenta los pagos fallidos y la API informa de su salud a la infraestructura.

### Conceptos clave

1. **Background Service (Worker):** proceso en segundo plano, desacoplado de las peticiones HTTP. Ideal para recuperación y mantenimiento.
2. **Health Checks:** endpoints (`/health`) para saber si el servicio funciona.
   - **Liveness:** "¿Estás vivo?" Si no, se reinicia el contenedor.
   - **Readiness:** "¿Puedes trabajar?" Si no, no se envía tráfico hasta que reconecte con la base de datos.
3. **Inyección de dependencias en consola:** un Worker no tiene contexto HTTP. Al reutilizar servicios web (como `HttpBillingService`), cuidado con `IHttpContextAccessor`.

### Laboratorio 1: el Worker de rescate

Un servicio aislado que revisa `PendingPayments` y reintenta la operación.

#### 1. Configuración del proyecto

`B2BOrders.Workers.csproj`

```xml
<ItemGroup>
  <FrameworkReference Include="Microsoft.AspNetCore.App" />

  <PackageReference Include="Microsoft.Extensions.Http.Polly" Version="X.X.X" />
</ItemGroup>
```

#### 2. Configuración de servicios

> **Truco:** si un servicio compartido pide `IHttpContextAccessor`, hay que registrarlo aunque en el Worker sea `null`, para que no falle al arrancar.

`B2BOrders.Workers/Program.cs`

```csharp
// Accessor vacío para que HttpBillingService no falle
builder.Services.AddHttpContextAccessor();

// BBDD (misma ConnectionString que la API)
builder.Services.AddDbContext<OrdersDbContext>(...);

// Polly para reintentos HTTP
builder.Services.AddHttpClient<IBillingService, HttpBillingService>(...)
    .AddTransientHttpErrorPolicy(b => b.WaitAndRetryAsync(3, _ => TimeSpan.FromSeconds(2)));

builder.Services.AddHostedService<Worker>();
```

#### 3. Lógica del bucle

> **Importante:** `DbContext` es _Scoped_ y el Worker es _Singleton_, así que hay que crear el scope manualmente.

`Worker.cs`

```csharp
while (!stoppingToken.IsCancellationRequested)
{
    using var scope = _serviceProvider.CreateScope(); // Obligatorio
    var dbContext = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

    // Lógica: Leer -> Reintentar -> Borrar si éxito
    var pending = await dbContext.PendingPayments.ToListAsync();
    // ...

    await Task.Delay(10000, stoppingToken); // Descanso
}
```

### Laboratorio 2: Health Checks (API)

`B2BOrders.Api/Program.cs`

```csharp
// 1. Añadir comprobaciones (requiere paquetes NuGet específicos)
builder.Services.AddHealthChecks()
    .AddSqlServer(Configuration.GetConnectionString("DefaultConnection"));

// 2. Exponer rutas
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = _ => true });  // Check completo
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });  // Solo ping
```

### Resolución de problemas

Errores reales encontrados durante la sesión:

| Error / síntoma                                             | Causa                                                               | Solución                                                                                                                                       |
| ----------------------------------------------------------- | ------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------- |
| `CS1061: ...AddTransientHttpErrorPolicy...`                 | El Worker no tiene el paquete de Polly                              | `dotnet add B2BOrders.Workers package Microsoft.Extensions.Http.Polly`                                                                         |
| `CS0411: ...AddSqlServer...`                                | La API no tiene el paquete de HealthChecks para SQL                 | `dotnet add B2BOrders.Api package AspNetCore.HealthChecks.SqlServer`                                                                           |
| `Unable to resolve service for type 'IHttpContextAccessor'` | `HttpBillingService` lo pide y el Worker no lo registra por defecto | Añadir `<FrameworkReference Include="Microsoft.AspNetCore.App" />` al `.csproj` y `builder.Services.AddHttpContextAccessor();` en `Program.cs` |
| `Login failed for user 'sa'`                                | El Worker no comparte los User Secrets de la API                    | `dotnet user-secrets set ... --project B2BOrders.Workers` con las mismas claves                                                                |
