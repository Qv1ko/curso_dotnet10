# Tema 11: Observabilidad Avanzada y Monitorización en Microservicios (.NET 10)

## Índice

**Manual teórico**

1. [Fundamentos de la observabilidad en arquitecturas distribuidas](#1-fundamentos-de-la-observabilidad-en-arquitecturas-distribuidas)
2. [Implementación de la observabilidad en .NET 10](#2-implementación-de-la-observabilidad-en-net-10)
3. [Diseño de una estrategia de monitorización efectiva](#3-diseño-de-una-estrategia-de-monitorización-efectiva)
4. [Análisis de incidentes y reducción del MTTR](#4-análisis-de-incidentes-y-reducción-del-mttr)
5. [Antipatrones comunes en la observabilidad](#5-antipatrones-comunes-en-la-observabilidad)

**Cuadernillos prácticos (proyecto B2BOrders)**

- [11.1 Introducción a OpenTelemetry y trazas](#111-introducción-a-opentelemetry-y-trazas)
- [11.2 IDs de correlación y propagación](#112-ids-de-correlación-y-propagación)
- [11.3 Métricas y checklist de observabilidad](#113-métricas-y-checklist-de-observabilidad)

**Cierre**

- [Notas de coherencia entre manual y cuadernillos](#notas-de-coherencia-entre-manual-y-cuadernillos)
- [Checklist final de producción](#checklist-final-de-producción)

---

# MANUAL TEÓRICO

## 1. Fundamentos de la observabilidad en arquitecturas distribuidas

### 1.1. Observabilidad frente a monitorización tradicional

|          | Monitorización tradicional                             | Observabilidad                                                                             |
| -------- | ------------------------------------------------------ | ------------------------------------------------------------------------------------------ |
| Pregunta | "¿Está el sistema funcionando correctamente?"          | "¿**Por qué** no funciona correctamente?"                                                  |
| Enfoque  | Datos predefinidos (CPU, memoria, disco) en dashboards | Propiedad del sistema: entender su estado interno a partir de sus salidas externas         |
| Alcance  | Reactivo, limitado a fallos ya conocidos               | Permite responder preguntas desconocidas ("¿por qué la petición del usuario X tarda 5 s?") |

En microservicios .NET 10, una petición puede desencadenar llamadas a decenas de servicios, bases de datos y colas. Saber que la CPU está al 90 % no indica qué servicio causó el pico ni qué transacción de negocio se vio afectada. La observabilidad aporta ese contexto.

### 1.2. Los tres pilares

#### 1.2.1. Logs estructurados: eventos discretos

- Un **log** es un texto inmutable que describe un evento en un momento concreto.
- Los logs deben ser **estructurados** (típicamente JSON): las variables se mantienen como propiedades independientes en lugar de concatenarse en una cadena.
- Permiten indexar y consultar en Elasticsearch, Splunk o Azure Log Analytics (`UserId == 123`, `Action == "Checkout"`).
- Son indispensables para el máximo nivel de detalle sobre un error o transacción concreta.

#### 1.2.2. Métricas: estados y tendencias

- Representaciones **numéricas agregadas** a lo largo del tiempo (contador, media en una ventana…).
- Ocupan poco almacenamiento y son baratas de procesar, **siempre que sus etiquetas tengan pocos valores posibles** (ver 5.2).
- Ideales para dashboards y reglas de alerta (p. ej. "¿la tasa de HTTP 500 supera el 5 % en 5 min?").

#### 1.2.3. Trazas distribuidas: el recorrido de la petición

- Una **traza** es el recorrido completo de una petición por múltiples servicios.
- Se compone de **Spans**: unidades de trabajo (consulta a BD, llamada HTTP, procesamiento de un mensaje), cada uno con nombre, inicio, duración y metadatos.
- Muestran cuánto tiempo se pasa en cada componente (validación, inventario, base de datos…).

### 1.3. Sinergia de los pilares

Flujo ideal de resolución:

1. **Métricas para alertar**: detectan la anomalía (p. ej. latencia de pagos de 200 ms → 2000 ms).
2. **Trazas para aislar**: muestran _dónde_ está el retraso (p. ej. una llamada síncrona al servicio antifraude).
3. **Logs para diagnosticar**: filtrados por `TraceId`, revelan la causa (p. ej. timeout contra una API de terceros).

En .NET 10, los logs emitidos durante una actividad pueden llevar `TraceId` y `SpanId` (el proveedor OpenTelemetry de `ILogger` y el sink OpenTelemetry de Serilog los añaden automáticamente). Para saltar de traza a logs, **los logs deben exportarse con ese identificador al mismo sistema que las trazas**. Si los logs solo van a consola y las trazas por OTLP, esa correlación no existe.

---

## 2. Implementación de la observabilidad en .NET 10

El código de la aplicación **no depende de OpenTelemetry para emitir telemetría**; usa las API de la plataforma:

| Señal    | API de .NET                                          |
| -------- | ---------------------------------------------------- |
| Logs     | `ILogger`                                            |
| Métricas | `Meter` (`System.Diagnostics.Metrics`)               |
| Trazas   | `ActivitySource` / `Activity` (`System.Diagnostics`) |

El **SDK de OpenTelemetry** (paquetes NuGet) recoge esa telemetría y la exporta, normalmente por **OTLP**.

**Paquetes NuGet:** `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http` y, si se usa Serilog, `Serilog.AspNetCore` y `Serilog.Sinks.OpenTelemetry`.

### 2.1. Logs estructurados

Hay dos opciones válidas; lo importante es que los logs lleguen al mismo sistema que las trazas y lleven su `TraceId`.

**Opción A: Serilog** (enrutamiento flexible a múltiples sinks y enriquecedores). `Serilog.Sinks.OpenTelemetry` envía por OTLP e incluye `TraceId`/`SpanId` de `Activity.Current`.

```csharp
using Serilog;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .MinimumLevel.Override("System", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Environment", builder.Environment.EnvironmentName)
    // Consola para desarrollo
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}")
    // Logs al mismo destino OTLP que las trazas y las métricas
    .WriteTo.OpenTelemetry(options =>
    {
        options.Endpoint = "http://localhost:4317"; // gRPC, valor por defecto
        options.Protocol = OtlpProtocol.Grpc;
        options.ResourceAttributes = new Dictionary<string, object>
        {
            ["service.name"] = "PaymentService" // mismo nombre que en las trazas
        };
    })
    .CreateLogger();

builder.Host.UseSerilog(); // Sustituye el sistema de logging por defecto
var app = builder.Build();
```

**Opción B: logging nativo con OpenTelemetry** (sin Serilog):

```csharp
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true; // guarda también el texto formateado
    logging.IncludeScopes = true;           // incluye propiedades de los ámbitos (BeginScope)
});
```

> ⚠️ No mezclar ambas opciones: `UseSerilog()` sustituye a los proveedores de `ILogger`, así que con Serilog activo el proveedor de la opción B no recibe logs.

#### 2.1.1. Enriquecimiento con contexto de negocio

```csharp
// ANTIPATRÓN: log no estructurado (la interpolación genera un texto distinto en cada llamada)
_logger.LogInformation($"El usuario {userId} ha creado el pedido {orderId} por un importe de {amount}");

// PATRÓN CORRECTO: plantilla de mensaje (Message Template)
_logger.LogInformation("El usuario {UserId} ha creado el pedido {OrderId} por un importe de {Amount}",
    userId, orderId, amount);
```

Esto crea campos indexables (`UserId`, `OrderId`, `Amount`) y permite consultas como `Amount > 1000 AND UserId = 456`.

Para logs de alta frecuencia, el generador de código **`[LoggerMessage]`** crea en compilación un método tipado y evita trabajo en cada llamada:

```csharp
public static partial class PaymentLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Pago {PaymentId} rechazado por la pasarela con código {Code}")]
    public static partial void PaymentRejected(this ILogger logger, Guid paymentId, string code);
}
// Uso: _logger.PaymentRejected(paymentId, "51");
```

Para que varios logs compartan una propiedad: `using (_logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = orderId })) { ... }`

### 2.2. Métricas nativas con `System.Diagnostics.Metrics`

API alineada con el modelo de métricas de OpenTelemetry (el SDK la recoge directamente). Registrar una medida es barato y seguro entre hilos. Se obtiene un **`Meter`** (agrupa instrumentos); con inyección de dependencias se crea con **`IMeterFactory`** (registrado automáticamente por el host desde .NET 8).

#### 2.2.1. Instrumentos

| Instrumento                 | Descripción                                                                                                                         | Ejemplo                                   |
| --------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------- |
| **Counter**                 | Solo incrementa                                                                                                                     | Peticiones, errores, elementos procesados |
| **Histogram**               | Distribución de valores; permite percentiles (p95, p99)                                                                             | Latencias, tamaños                        |
| **UpDownCounter**           | Sube y baja                                                                                                                         | Elementos en cola, conexiones activas     |
| **Gauge / ObservableGauge** | Valor actual. `ObservableGauge` lo lee mediante función en cada recolección; `Gauge<T>` (desde .NET 9) registra el valor al cambiar | Pagos en curso                            |

**Convenciones OpenTelemetry:**

- Nombres en minúsculas, jerárquicos, separados por puntos (guion bajo entre palabras de un mismo tramo).
- Unidades UCUM (`s` segundos, `{payment}` recuentos descriptivos).
- Duración en **segundos** como `double`.
- Etiquetas con **pocos valores posibles**: cada combinación distinta es una serie almacenada por separado.

**Ejemplo: métricas de negocio de un servicio de pagos**

```csharp
using System.Diagnostics.Metrics;

public class PaymentMetrics
{
    public const string MeterName = "Ecommerce.PaymentService";
    private readonly Counter<int> _paymentsProcessed;
    private readonly Histogram<double> _paymentDuration;
    private int _pendingPayments;

    public PaymentMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName, "1.0.0");

        _paymentsProcessed = meter.CreateCounter<int>(
            name: "ecommerce.payments.processed",
            unit: "{payment}",
            description: "Número de pagos procesados");

        _paymentDuration = meter.CreateHistogram<double>(
            name: "ecommerce.payments.duration",
            unit: "s",
            description: "Duración del procesamiento de un pago");

        // Se evalúa cada vez que se recogen las métricas
        meter.CreateObservableGauge(
            name: "ecommerce.payments.pending",
            observeValue: () => Volatile.Read(ref _pendingPayments),
            unit: "{payment}",
            description: "Pagos en curso");
    }

    // Etiquetas de baja cardinalidad: método de pago y resultado
    public void RecordPayment(string paymentMethod, bool success, double seconds)
    {
        var method = new KeyValuePair<string, object?>("payment.method", paymentMethod);
        var result = new KeyValuePair<string, object?>("payment.result", success ? "success" : "failure");
        _paymentsProcessed.Add(1, method, result);
        _paymentDuration.Record(seconds, method, result);
    }

    public void PaymentStarted() => Interlocked.Increment(ref _pendingPayments);
    public void PaymentFinished() => Interlocked.Decrement(ref _pendingPayments);
}
```

Se registra como singleton (`builder.Services.AddSingleton<PaymentMetrics>();`) y la duración se mide con `Stopwatch`:
`var sw = Stopwatch.StartNew(); ... metrics.RecordPayment("card", true, sw.Elapsed.TotalSeconds);`

**Métricas que ya emite la plataforma** (desde .NET 8):

- `http.server.request.duration` (medidor `Microsoft.AspNetCore.Hosting`).
- `http.client.request.duration` (medidor `System.Net.Http`).
- Son histogramas en segundos con atributos como `http.request.method`, `http.route`, `http.response.status_code`; con ellos se construye el panel RED (3.1.1).
- ASP.NET Core 10 añade métricas de autenticación y autorización (`Microsoft.AspNetCore.Authentication`, `Microsoft.AspNetCore.Authorization`), p. ej. `aspnetcore.authorization.attempts`.

**Exportar a Prometheus.** Prometheus sondea (_scrape_) un endpoint HTTP. Paquete `OpenTelemetry.Exporter.Prometheus.AspNetCore` (versión preliminar: `dotnet add package --prerelease ...`):

```csharp
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics
        .AddMeter(PaymentMetrics.MeterName)
        .AddPrometheusExporter());      // 1. Exportador en el proveedor de métricas

var app = builder.Build();
app.MapPrometheusScrapingEndpoint();    // 2. Endpoint /metrics
```

En formato Prometheus los puntos pasan a guiones bajos y se añaden sufijos: `ecommerce.payments.processed` → `ecommerce_payments_processed_total`; `ecommerce.payments.duration` → `ecommerce_payments_duration_seconds` (las unidades entre llaves, como `{payment}`, no añaden sufijo). La documentación del exportador recomienda **OTLP para producción** y proteger el endpoint antes de exponerlo.

### 2.3. Trazabilidad distribuida con OpenTelemetry

OpenTelemetry (OTel) es el estándar abierto de la CNCF para generar, capturar y exportar telemetría. En .NET las trazas se crean con `ActivitySource`/`Activity` y el SDK las exporta.

**Configuración completa con las tres señales y OTLP:**

```csharp
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

builder.Logging.AddOpenTelemetry(logging =>   // opción B del apartado 2.1
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
});

builder.Services.AddSingleton<PaymentMetrics>();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService(serviceName: "PaymentService", serviceVersion: "1.0.0"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()              // peticiones HTTP entrantes
        .AddHttpClientInstrumentation()              // llamadas HTTP salientes
        .AddSource(PaymentProcessor.SourceName))     // trazas propias
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()              // http.server.request.duration y demás
        .AddHttpClientInstrumentation()              // http.client.request.duration
        .AddMeter(PaymentMetrics.MeterName))         // métricas propias
    .UseOtlpExporter();                              // exporta logs, métricas y trazas por OTLP
```

- `UseOtlpExporter()` configura **un único exportador para las tres señales**.
- El destino se fija con variables de entorno estándar: `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317`; `OTEL_SERVICE_NAME` y `OTEL_RESOURCE_ATTRIBUTES` fijan atributos del recurso sin tocar código.
- SQL Server: paquete `OpenTelemetry.Instrumentation.SqlClient` (`.AddSqlClientInstrumentation()`).

**Spans propios con `ActivitySource`** (la instrumentación automática cubre HTTP; las operaciones internas necesitan spans explícitos):

```csharp
using System.Diagnostics;

public class PaymentProcessor(PaymentMetrics metrics, ILogger<PaymentProcessor> logger)
{
    public const string SourceName = "Ecommerce.PaymentService";
    private static readonly ActivitySource Source = new(SourceName);

    public async Task<bool> ProcessAsync(Guid paymentId, string method, CancellationToken ct)
    {
        // StartActivity devuelve null si nadie escucha la fuente: por eso '?.'
        using var activity = Source.StartActivity("payment.process");
        activity?.SetTag("payment.method", method);

        var sw = Stopwatch.StartNew();
        metrics.PaymentStarted();
        try
        {
            await Task.Delay(50, ct); // aquí iría la llamada a la pasarela
            metrics.RecordPayment(method, success: true, sw.Elapsed.TotalSeconds);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message); // marca el span como fallido
            logger.LogError(ex, "Error procesando el pago {PaymentId}", paymentId);
            metrics.RecordPayment(method, success: false, sw.Elapsed.TotalSeconds);
            return false;
        }
        finally
        {
            metrics.PaymentFinished();
        }
    }
}
```

El span `payment.process` queda como hijo del span HTTP que lo originó, y el log de error lleva el mismo `TraceId`. **El nombre de `AddSource` debe coincidir exactamente con el del `ActivitySource`**; si no, sus spans no se exportan.

#### 2.3.1. Propagación del contexto (TraceId y SpanId)

El mayor desafío técnico es que el `TraceId` se propague de un servicio a otro. .NET lo hace automáticamente en HTTP siguiendo el estándar **W3C Trace Context**: `HttpClient` añade la cabecera `traceparent` (y `tracestate` si existe).

Ejemplo: `traceparent: 00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01`

| Campo              | Significado                                           |
| ------------------ | ----------------------------------------------------- |
| `00`               | Versión del formato                                   |
| `4bf92f35...4736`  | `TraceId` global (identifica la petición completa)    |
| `00f067aa0ba902b7` | `SpanId` del span que hace la llamada (el padre)      |
| `01`               | Flags (si la traza está siendo muestreada/registrada) |

El receptor (.NET, Java, Go… siempre que soporte W3C) extrae la cabecera, adopta el `TraceId` y crea un span hijo.

**Propagación manual en mensajería.** Si el broker o la biblioteca no propaga el contexto, hay que hacerlo con `Propagators.DefaultTextMapPropagator` (paquete `OpenTelemetry.Api`, que llega con `OpenTelemetry.Extensions.Hosting`). **No basta con copiar `Activity.Current?.Id`** en una cabecera: el propagador escribe `traceparent`, `tracestate` y el _baggage_ en formato estándar.

```csharp
using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

public static class MessageTracing
{
    public const string SourceName = "Ecommerce.Messaging";
    private static readonly ActivitySource Source = new(SourceName);
    private static readonly TextMapPropagator Propagator = Propagators.DefaultTextMapPropagator;

    // PRODUCTOR: crea un span "send" y escribe su contexto en las cabeceras del mensaje
    public static Activity? StartSend(string queue, IDictionary<string, string> headers)
    {
        var activity = Source.StartActivity($"{queue} send", ActivityKind.Producer);
        var context = activity?.Context ?? Activity.Current?.Context ?? default;
        Propagator.Inject(new PropagationContext(context, Baggage.Current), headers,
            (carrier, key, value) => carrier[key] = value);
        return activity;
    }

    // CONSUMIDOR: lee el contexto de las cabeceras y crea un span "process" hijo del productor
    public static Activity? StartProcess(string queue, IReadOnlyDictionary<string, string> headers)
    {
        var parent = Propagator.Extract(default, headers,
            (carrier, key) => carrier.TryGetValue(key, out var value) ? new[] { value } : Array.Empty<string>());
        Baggage.Current = parent.Baggage;
        return Source.StartActivity($"{queue} process", ActivityKind.Consumer, parent.ActivityContext);
    }
}
```

- Productor: `using var activity = MessageTracing.StartSend("orders", headers);` antes de publicar.
- Consumidor: `using var activity = MessageTracing.StartProcess("orders", headers);` al recibir.
- Ambos servicios deben registrar la fuente con `.AddSource(MessageTracing.SourceName)`.

### 2.4. Visualización en local: panel de Aspire

Contenedor independiente que recibe OTLP y muestra logs estructurados, métricas y trazas, sin montar Prometheus, Jaeger ni backend de logs:

```bash
docker run --rm -it -p 18888:18888 -p 4317:18889 --name aspire-dashboard \
  mcr.microsoft.com/dotnet/aspire-dashboard:latest
```

- Interfaz en `http://localhost:18888` (la primera vez pide el token que muestra la salida del contenedor).
- La aplicación envía con `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317`.
- Los histogramas muestran P50, P90 y P99, y desde un punto se puede saltar a su traza.
- **Es una herramienta de desarrollo, no para monitorizar producción.**
- En soluciones con Aspire, el proyecto **ServiceDefaults** (`dotnet new aspire-servicedefaults`, paquete `Aspire.ProjectTemplates`) ya contiene la configuración OTel con OTLP; cada servicio la activa con `builder.AddServiceDefaults()` (además añade health checks y resiliencia para `HttpClient`). Puede usarse sin el resto de Aspire.

---

## 3. Diseño de una estrategia de monitorización efectiva

Tener datos no sirve si nadie los interpreta. No todas las métricas tienen la misma importancia: monitorizar todo con igual prioridad genera ruido y oculta los problemas reales.

### 3.1. Selección de KPIs

#### 3.1.1. Método RED (servicios y APIs, perspectiva del consumidor)

1. **Rate**: peticiones por segundo (volumen de tráfico).
2. **Errors**: número o porcentaje de peticiones fallidas (en HTTP, típicamente 5xx). Es el indicador más claro de un incidente.
3. **Duration**: tiempo de respuesta. **No solo promedio: usar percentiles (p90, p95, p99)**, porque un promedio puede ocultar que el 5 % de usuarios sufre esperas inaceptables.

#### 3.1.2. Método USE (recursos de infraestructura: nodos, contenedores, discos, BD)

1. **Utilization**: % de tiempo que el recurso estuvo ocupado (CPU al 85 %).
2. **Saturation**: trabajo adicional que no puede procesarse y espera en cola (hilos o peticiones encoladas). Un recurso puede estar al 100 % de utilización sin estar saturado; la saturación indica un cuello de botella inminente.
3. **Errors**: errores de hardware o recurso (fallos de lectura de disco, conexiones rechazadas).

### 3.2. Umbrales y reglas de alerta

#### 3.2.1. Alertas estáticas frente a dinámicas

|                | Estáticas                                                    | Dinámicas (basadas en anomalías)                                                                                  |
| -------------- | ------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------- |
| Funcionamiento | Umbrales fijos ("CPU > 90 % durante 5 min", "disco < 10 GB") | Línea base estadística / ML según hora y día                                                                      |
| Ventajas       | Fáciles de configurar; útiles para límites físicos absolutos | Reducen falsos positivos en tráfico muy variable                                                                  |
| Inconvenientes | Falsas alarmas con picos legítimos (campañas de marketing)   | Más complejas de configurar                                                                                       |
| Ejemplo        |                                                              | "Alertar si la tasa de errores es 3 desviaciones estándar superior a la media histórica de un martes a esta hora" |

#### 3.2.2. Prevención de la fatiga de alertas

La **fatiga de alertas** ocurre cuando el equipo ignora sistemáticamente las notificaciones y las importantes quedan enterradas. Reglas:

1. **Alertar sobre síntomas, no sobre causas.** No "la base de datos está lenta", sino "la latencia p99 del servicio de pagos supera 2 s".
2. **Toda alerta debe ser procesable (actionable).** Si la respuesta a las 3:00 AM es "es normal, ya bajará", se elimina o reconfigura.
3. **Agrupación (grouping).** Si un fallo de red tumba 15 microservicios, un único incidente, no 15 correos.

---

## 4. Análisis de incidentes y reducción del MTTR

El **MTTR** (_Mean Time To Recovery_) mide la eficacia del equipo de operaciones ante incidentes; un sistema observable ayuda a reducirlo.

### 4.1. Flujo de resolución de incidentes

#### 4.1.1. Detección, triaje y diagnóstico

1. **Detección**: la monitorización identifica la anomalía y notifica al ingeniero de guardia.
2. **Triaje**: evaluar impacto (¿todos los usuarios o un subconjunto?, ¿crítico o menor?). El objetivo es **priorizar y decidir si escalar**, no arreglar.
3. **Diagnóstico**: la fase donde más aporta la observabilidad (dashboards, trazas y logs para hallar el componente y la causa raíz).
4. **Mitigación**: solución temporal (reiniciar contenedor, rollback, aumentar capacidad). _Es más importante restaurar el servicio rápido que encontrar el bug perfecto._
5. **Resolución**: parche definitivo, después, en horario laboral normal.

### 4.2. Correlación de datos para el RCA

El **Análisis de Causa Raíz** descubre la razón fundamental del incidente; en microservicios requiere correlacionar datos entre sistemas.

#### 4.2.1. Ejemplo práctico: diagnóstico de un cuello de botella

**Contexto:** a las 10:30 AM salta una alerta: latencia p95 del `API Gateway` > 1,5 s.

**Paso 1: Métricas (el "qué").** En Grafana, el panel RED del `API Gateway`: Rate normal, Errors a 0, Duration con un pico claro. Problema de rendimiento, no de disponibilidad.

**Paso 2: Trazas (el "dónde").** En Jaeger se filtran trazas del `API Gateway` > 1,5 s en los últimos 10 min. Diagrama de Gantt de una traza lenta:

```
API Gateway (1.8s)
└─ OrderService (1.75s)
   ├─ InventoryService (0.05s)
   └─ PaymentService (1.65s)        <-- CUELLO DE BOTELLA
      └─ PaymentDatabase (1.60s)
```

**Paso 3: Logs (el "por qué").** Todos los servicios exportan logs por OTLP con `TraceId`. Se copia el `TraceId` (ej. `4bf92f3577b34da6a3ce929d0e0e4736`) y se filtra en el sistema de logs centralizado, luego por `PaymentService`, que tiene habilitada a nivel `Information` la categoría `Microsoft.EntityFrameworkCore.Database.Command` (EF Core registra cada comando con su duración):

```
Executed DbCommand (1,602ms) [Parameters=[@tenantId='?' (DbType = Int32)], CommandType='Text', CommandTimeout='30']
SELECT [p].[Id], [p].[Amount], [p].[CreatedAt] FROM [Payments] AS [p]
WHERE [p].[Status] = N'Pending' AND [p].[TenantId] = @tenantId
```

Notas:

- EF Core **no emite por defecto ningún aviso de "consulta lenta"**: la duración aparece en ese evento informativo (o en el span de BD con la instrumentación de SqlClient).
- El valor del parámetro sale como `?` porque EF Core no registra datos de parámetros salvo que se active `EnableSensitiveDataLogging`.

**Conclusión del RCA:** la consulta filtra por `Status` y `TenantId` y la tabla carece de índice para esa combinación; al crecer la tabla, el motor recorre muchas más filas de las necesarias.

**Mitigación:** el equipo de BD añade el índice. Incidente resuelto en poco tiempo gracias a la correlación métricas → trazas → logs.

### 4.3. Mejora continua de la resiliencia

Todo incidente grave debe seguirse de un **post-mortem sin culpa (Blameless Post-Mortem)** con la línea de tiempo, la causa raíz y, sobre todo, los **Action Items**. Preguntas clave desde la observabilidad:

- ¿Detectamos el problema antes que nuestros clientes? Si no, ¿qué métrica o alerta nos faltó?
- ¿Tuvimos información suficiente en logs y trazas para diagnosticarlo rápido? Si no, ¿qué instrumentación añadir?

---

## 5. Antipatrones comunes en la observabilidad

### 5.1. Registro excesivo (_log spamming_)

- **Problema:** registrar cada paso (iteraciones de bucles, datos binarios masivos) satura la red, dispara costes de ingesta (Datadog, Splunk cobran por volumen) y dificulta encontrar información útil.
- **Solución:** usar los niveles de log estrictamente:

| Nivel             | Uso                                                                                                                              |
| ----------------- | -------------------------------------------------------------------------------------------------------------------------------- |
| `Error` / `Fatal` | Solo fallos que requieren atención o rompen el flujo de negocio                                                                  |
| `Warning`         | Situaciones anómalas recuperadas (reintentos con Polly o `Microsoft.Extensions.Http.Resilience`)                                 |
| `Information`     | Hitos importantes del negocio ("Pedido completado"). Conciso                                                                     |
| `Debug` / `Trace` | Detalle para desarrollo. **Nunca habilitados por defecto en producción**; solo activarse dinámicamente durante una investigación |

### 5.2. Métricas sin contexto de negocio

- **Problema:** con "50 errores HTTP 500 por minuto" se sabe que hay un problema, pero no a quién afecta (¿cliente clave o entorno de pruebas?).
- **Solución:** enriquecer con etiquetas dimensionales de negocio **con pocos valores posibles**: `plan.type` (Premium/Basic), `region`, `payment.method`.
- **Cuidado con la cardinalidad:** cada combinación distinta de etiquetas es una serie temporal. Etiquetas como `TenantId`, `UserId`, `OrderId` o una URL con identificadores multiplican las series, disparan memoria y coste, y muchas herramientas acaban descartando datos. La documentación de .NET sitúa en torno a **mil combinaciones por instrumento** el rango seguro (y bastante menos para histogramas). La información por cliente concreto se busca en **trazas y logs**, que sí admiten valores únicos.

### 5.3. Trazas incompletas o rotas entre servicios

- **Problema:** perder el contexto al publicar en una cola. Si el Servicio A publica `OrderCreated` y el B lo consume sin `TraceId` en los metadatos, parecen dos operaciones desconectadas y se imposibilita el diagnóstico extremo a extremo.
- **Solución:** propagar el contexto en todos los protocolos.
  - **MassTransit** y **NServiceBus** propagan el contexto OTel por sí mismas. NServiceBus es comercial y MassTransit, desde la v9, también se distribuye con licencia comercial.
  - Con el cliente del broker directamente: `Propagators.DefaultTextMapPropagator.Inject` (productor) y `Extract` (consumidor), como en 2.3.1.
  - Copiar solo `Activity.Current?.Id` **no es suficiente**: se pierden `tracestate` y el baggage.

---

# CUADERNILLOS PRÁCTICOS (Bloque 11: Observabilidad Avanzada)

Proyecto de práctica: **B2BOrders** (monolito modular con API, Infrastructure y un servicio externo de facturación).

---

## 11.1 Introducción a OpenTelemetry y trazas

**Duración:** 10-15 min | **Nivel:** Intermedio

**Objetivo:** instrumentar la API para generar trazas distribuidas que permitan visualizar el flujo completo de una petición (Controller → HttpClient → Dependencias) directamente en la consola.

### Conceptos clave

1. **Observabilidad:** capacidad de entender el estado interno de un sistema a partir de sus datos externos (logs, métricas y trazas).
2. **OpenTelemetry (OTel):** estándar de la industria (CNCF) para generar y recopilar telemetría. No es una herramienta de visualización (como Grafana), sino el "productor" de los datos.
3. **Traza (Trace):** el viaje completo de una petición a través de todos los servicios.
4. **Span:** cada "paso" dentro de una traza (ej. "Llamada a base de datos", "Petición HTTP saliente").

### Laboratorio 1: Instalación de paquetes

Terminal en `B2BOrders.Api`:

```powershell
dotnet add package OpenTelemetry.Extensions.Hosting
dotnet add package OpenTelemetry.Instrumentation.AspNetCore
dotnet add package OpenTelemetry.Instrumentation.Http
dotnet add package OpenTelemetry.Exporter.Console
```

### Laboratorio 2: Configuración en `Program.cs`

Archivo: `B2BOrders.Api/Program.cs`

```csharp
using OpenTelemetry.Trace;      // No olvidar este using
using OpenTelemetry.Resources;

// ... (CreateBuilder)

// Nombre del servicio (vital para identificarlo luego en herramientas gráficas)
var serviceName = "B2BOrders.Api";

builder.Services.AddOpenTelemetry()
    .WithTracing(tracerProviderBuilder =>
    {
        tracerProviderBuilder
            .AddSource(serviceName)
            .SetResourceBuilder(
                ResourceBuilder.CreateDefault()
                    .AddService(serviceName: serviceName, serviceVersion: "1.0.0"))
            // 1. Instrumentación automática de la API (entrada)
            .AddAspNetCoreInstrumentation()
            // 2. Instrumentación automática de llamadas salientes (salida)
            .AddHttpClientInstrumentation()
            // 3. Exportador (destino de los datos)
            .AddConsoleExporter();
    });

// ... (resto de servicios)
```

### Laboratorio 3: Interpretación de trazas

Al ejecutar la API y lanzar una petición (ej. `POST /orders/1012/pay`), la consola muestra bloques estructurados:

```text
Activity.TraceId: a1b2c3d4...        (ID único de toda la operación)
Activity.SpanId: 99887766...         (ID de este paso concreto)
Activity.TraceFlags: Recorded
Activity.ActivitySourceName: OpenTelemetry.Instrumentation.AspNetCore
Activity.DisplayName: POST /orders/{id}/pay
Activity.Kind: Server
Activity.StartTime: 2026-01-17T18:00:00.0000000Z
Activity.Duration: 00:00:00.1540000
Activity.Tags:
    http.method: POST
    http.url: http://localhost:5144/orders/1012/pay
    http.status_code: 200
    ...
```

Si hay llamadas externas (`HttpClient`), aparece otro bloque similar con `Activity.Kind: Client` y `http.url` apuntando a la API de facturación (`http://localhost:5254/...`). **Ambos bloques comparten el mismo `TraceId`.**

### Troubleshooting

| Problema                  | Causa probable                                                     | Solución                                                               |
| ------------------------- | ------------------------------------------------------------------ | ---------------------------------------------------------------------- |
| No veo nada en la consola | Falta `.AddConsoleExporter()` o los paquetes no se instalaron bien | Revisar `Program.cs`, guardar cambios y reiniciar la API               |
| Error de compilación      | Faltan los `using`                                                 | Añadir `using OpenTelemetry.Trace;` y `using OpenTelemetry.Resources;` |
| Versiones incompatibles   | .NET 10 es muy nuevo y algunas versiones viejas de OTel fallan     | Usar versiones recientes (1.10.0 o superior) en el `.csproj`           |

---

## 11.2 IDs de correlación y propagación

**Duración:** 10-15 min | **Nivel:** Intermedio

**Objetivo:** implementar un identificador de negocio (`X-Correlation-Id`) que viaje por toda la cadena de llamadas (API → Servicios → APIs externas) para poder buscar trazas completas en logs de texto.

### Conceptos clave

1. **Correlation ID (manual) vs Trace ID (automático):**
   - **Trace ID:** lo genera OpenTelemetry. Perfecto para herramientas gráficas (Jaeger/Aspire), pero difícil de leer o comunicar verbalmente.
   - **Correlation ID:** lo genera el cliente o el middleware. Útil para búsquedas de texto simples (`grep`) o para rastrear tickets de soporte concretos.
2. **Middleware:** pieza de código que intercepta la petición HTTP antes de llegar al controlador; lugar ideal para leer/generar IDs.
3. **Propagación de contexto:** pasar información "invisible" (como el ID) desde la entrada de la API hasta capas profundas (Infraestructura) usando `HttpContext`.

### Laboratorio 1: El middleware

Archivo: `B2BOrders.Api/Middleware/CorrelationIdMiddleware.cs`

```csharp
public async Task InvokeAsync(HttpContext context)
{
    // 1. Intentar leer cabecera
    if (!context.Request.Headers.TryGetValue("X-Correlation-Id", out var correlationId))
    {
        // 2. Generar si no existe
        correlationId = Guid.NewGuid().ToString();
    }

    // 3. Guardar en el contexto (memoria de la petición)
    context.Items["X-Correlation-Id"] = correlationId.ToString();

    // 4. Continuar
    await _next(context);
}
```

### Laboratorio 2: Registro y configuración

**El orden en `Program.cs` es crítico**: el middleware debe ir antes de los controladores. Además, se necesita `IHttpContextAccessor` para acceder a los datos desde servicios inyectados.

Archivo: `B2BOrders.Api/Program.cs`

```csharp
// Permitir inyección de HttpContext en clases normales
builder.Services.AddHttpContextAccessor();

var app = builder.Build();
// ...
// ¡IMPORTANTE! Antes de MapControllers o MapEndpoints
app.UseMiddleware<CorrelationIdMiddleware>();
```

### Laboratorio 3: Propagación al exterior

Se modifica el cliente HTTP para leer el ID del contexto y "pegarlo" en la petición saliente.

Archivo: `B2BOrders.Infrastructure/Billing/HttpBillingService.cs` (requiere `IHttpContextAccessor` inyectado en el constructor).

```csharp
// Recuperar
var correlationId = _httpContextAccessor.HttpContext?.Items["X-Correlation-Id"]?.ToString();

// Inyectar en cabecera saliente
var requestMessage = new HttpRequestMessage(HttpMethod.Post, "/payments");
// ...
if (!string.IsNullOrEmpty(correlationId))
{
    requestMessage.Headers.Add("X-Correlation-Id", correlationId);
}
```

### Troubleshooting

| Error / Síntoma                                   | Causa                                                                                                 | Solución                                                                                             |
| ------------------------------------------------- | ----------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------- |
| `CS0234`: type or namespace `Http` does not exist | El proyecto Infrastructure (Class Library) no tiene acceso a ASP.NET Core por defecto                 | Añadir `<FrameworkReference Include="Microsoft.AspNetCore.App" />` en el `.csproj` de Infrastructure |
| `CS0103`: the name `requestDto` does not exist    | Discrepancia entre la variable declarada (`request`) y la usada (`requestDto`)                        | Unificar nombres; usar nombres claros                                                                |
| El ID no llega al servicio                        | Se olvidó registrar `app.UseMiddleware<CorrelationIdMiddleware>()` o se puso después de los Endpoints | Moverlo justo después de `UseHttpsRedirection`                                                       |

### Checklist del cuadernillo

- [ ] **Postman:** enviar `POST` con header `X-Correlation-Id: MI-PRUEBA`.
- [ ] **Logs:** verificar que aparece `CorrelationId: MI-PRUEBA` en la consola.
- [ ] **Respuesta:** verificar (opcionalmente) que la respuesta HTTP también incluye la cabecera.

---

## 11.3 Métricas y checklist de observabilidad

**Duración:** 15-20 min | **Nivel:** Avanzado

**Objetivo:** instrumentar la aplicación para responder preguntas de negocio ("¿Cuántos pedidos vendemos?") y de rendimiento ("¿Cuánto tardan los pagos?") mediante métricas numéricas exportables a Prometheus.

### Conceptos clave

1. **Métrica vs Log:** un log es un evento individual ("Pedido 123 creado"); una métrica es un dato agregado numérico ("Total pedidos: 55").
2. **Meter (medidor):** la "fábrica" de métricas. Debe tener un nombre único (ej. `B2BOrders.Metrics`) que **coincida exactamente** entre la configuración (`Program.cs`) y el uso (clases).
3. **Tipos de instrumentos:**
   - **Counter:** solo sube (ej. número de pedidos).
   - **Histogram:** mide distribuciones (ej. latencia de una API en ms).

### Laboratorio 1: Configuración del pipeline (`Program.cs`)

Hay que habilitar las métricas y **registrar el nombre del medidor personalizado** para que OpenTelemetry no lo ignore.

Archivo: `B2BOrders.Api/Program.cs`

```csharp
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()   // Métricas de CPU/RAM/HTTP
            .AddPrometheusExporter()          // Formato de salida
            // VITAL: si esto no coincide con el código, no verás nada
            .AddMeter("B2BOrders.Metrics");
    });

// ...
app.UseOpenTelemetryPrometheusScrapingEndpoint(); // Expone /metrics
```

### Laboratorio 2: El contador de negocio

Se instrumenta el caso de uso para contar cuántas veces se ejecuta con éxito.

Archivo: `CreateOrderHandler.cs`

```csharp
public class CreateOrderHandler : ...
{
    private readonly Counter<int> _ordersCreatedCounter;

    public CreateOrderHandler(..., IMeterFactory meterFactory)
    {
        // El nombre "B2BOrders.Metrics" debe ser IDÉNTICO al de Program.cs
        var meter = meterFactory.Create("B2BOrders.Metrics", "1.0.0");
        _ordersCreatedCounter = meter.CreateCounter<int>("orders_created");
    }

    public async Task<int> Handle(...)
    {
        // ... lógica de guardado ...

        // KeyValuePair con 'new' explícito (es un struct)
        _ordersCreatedCounter.Add(1, new KeyValuePair<string, object?>("customerId", request.CustomerId));

        // ...
    }
}
```

### Laboratorio 3: El histograma de latencia

Se mide cuánto tarda una dependencia externa crítica (Facturación).

Archivo: `HttpBillingService.cs`

```csharp
public class HttpBillingService : ...
{
    private readonly Histogram<double> _paymentDuration;

    public HttpBillingService(..., IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create("B2BOrders.Metrics", "1.0.0");
        _paymentDuration = meter.CreateHistogram<double>("payment_duration_milliseconds");
    }

    public async Task<PaymentResult> CreatePaymentAsync(...)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            // ... Llamada HTTP ...
        }
        finally
        {
            stopwatch.Stop();
            // Registrar el tiempo transcurrido
            _paymentDuration.Record(stopwatch.Elapsed.TotalMilliseconds,
                new KeyValuePair<string, object?>("orderId", OrderId));
        }
    }
}
```

### Troubleshooting

| Error / Síntoma                               | Causa                                                                                        | Solución                                                                                              |
| --------------------------------------------- | -------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------- |
| Las métricas no aparecen en `/metrics`        | El nombre del `Meter` en `Program.cs` no coincide con el de `meterFactory.Create(...)`       | Unificar todos los strings a `"B2BOrders.Metrics"`                                                    |
| `CS1955`: Non-invocable member `KeyValuePair` | `KeyValuePair` es una estructura (struct), no un método                                      | Añadir `new` delante: `new KeyValuePair<...>(...)`                                                    |
| `CS0234`: `Http` does not exist in namespace  | El proyecto Infrastructure (Class Library) no tiene acceso a componentes web (`HttpContext`) | Añadir `<FrameworkReference Include="Microsoft.AspNetCore.App" />` en el `.csproj` de Infraestructura |
| `CS0103`: name `requestDto` does not exist    | Inconsistencia al nombrar variables (`request` vs `requestDto`)                              | Refactorizar para que declaración y uso coincidan                                                     |

---

# CIERRE

## Notas de coherencia entre manual y cuadernillos

Los cuadernillos son prácticas simplificadas; conviene tener presentes estas diferencias con las recomendaciones del manual:

| Aspecto               | Cuadernillos (práctica)                                            | Manual (recomendado)                                                                                                                                                           |
| --------------------- | ------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Endpoint Prometheus   | `app.UseOpenTelemetryPrometheusScrapingEndpoint()`                 | `app.MapPrometheusScrapingEndpoint()` (con `OpenTelemetry.Exporter.Prometheus.AspNetCore`, versión preliminar). Comprobar cuál expone la versión del paquete instalada         |
| Exportador de trazas  | `AddConsoleExporter()` (solo para aprender)                        | OTLP (`UseOtlpExporter()`) para las tres señales; el exportador de Prometheus no se recomienda para producción                                                                 |
| Etiquetas de métricas | `customerId` y `orderId`                                           | **Evitar** `CustomerId`, `OrderId`, `TenantId`, etc. en métricas (alta cardinalidad). Usar `plan.type`, `region`, `payment.method`; el detalle por cliente va en trazas y logs |
| Nombres y unidades    | `orders_created`, `payment_duration_milliseconds` (ms)             | Convención OTel: `orders.created`, `payments.duration` en segundos (`s`)                                                                                                       |
| Correlación           | `X-Correlation-Id` manual vía middleware y `HttpContext.Items`     | Complementa (no sustituye) al `TraceId` W3C (`traceparent`), que `HttpClient` propaga automáticamente                                                                          |
| Logs con `TraceId`    | Logs en consola con `CorrelationId`                                | Exportar logs por OTLP con `TraceId`/`SpanId` al mismo sistema que las trazas                                                                                                  |
| Orden del middleware  | Justo después de `UseHttpsRedirection` / antes de `MapControllers` | Lo importante es que preceda a los endpoints y a cualquier log que deba llevar el ID                                                                                           |
