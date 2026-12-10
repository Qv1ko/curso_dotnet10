# Tema 10 - CQRS y Event Sourcing

## Índice

**Manual I: Separación de Lectura y Escritura y Event Sourcing en .NET 10**

1. Fundamentos de la Separación de Lectura y Escritura (CQRS)
2. Beneficios, Modelos Optimizados y Evaluación de CQRS
3. Fundamentos de Event Sourcing
4. Proyecciones y Modelos de Lectura en Event Sourcing
5. Implementación Conceptual y Práctica en .NET 10

**Cuadernillos del Alumno (laboratorio)**

- 10.1 CQRS y Vertical Slicing
- 10.2 Event Store y Auditoría
- 10.3 Proyecciones CQRS y Read Models

---

# Manual I: Separación de Lectura y Escritura y Event Sourcing en .NET 10

## 1. Fundamentos de la Separación de Lectura y Escritura (CQRS)

### 1.1. El Problema de los Modelos Únicos (CRUD Tradicional)

En las arquitecturas de software tradicionales, el patrón más extendido para la gestión de datos es el CRUD (_Create, Read, Update, Delete_). Este enfoque utiliza un único modelo de datos y una única representación de las entidades tanto para las operaciones que modifican el estado del sistema (escrituras) como para las operaciones que recuperan información (lecturas). Si bien este modelo es perfectamente válido y eficiente para aplicaciones sencillas, presenta limitaciones severas cuando la complejidad del dominio empresarial aumenta.

El problema fundamental radica en que las necesidades de lectura y escritura suelen ser diametralmente opuestas. Cuando escribimos datos, nuestro objetivo principal es garantizar la consistencia, aplicar reglas de negocio complejas, validar invariantes del dominio y asegurar que el sistema transita de un estado válido a otro. Para ello, como se vio en el tema de Domain-Driven Design (DDD), construimos agregados ricos en comportamiento.

Por el contrario, cuando leemos datos, el objetivo es mostrarlos en una interfaz de usuario o en un informe de la forma más rápida y directa posible. Las lecturas no necesitan validar reglas de negocio; simplemente necesitan recuperar datos, a menudo combinando múltiples tablas, filtrando, paginando y proyectando la información en Estructuras de Transferencia de Datos (DTOs) planas.

Al forzar a un único modelo a satisfacer ambos requisitos, terminamos con entidades sobrecargadas. Las entidades del dominio se llenan de propiedades que solo sirven para satisfacer vistas específicas de la interfaz de usuario, o peor aún, las consultas de lectura se ven obligadas a cargar grafos de objetos inmensos y complejos a través de Entity Framework Core 10, penalizando el rendimiento, solo para mostrar un listado simple en la pantalla del ordenador o del móvil.

### 1.2. Concepto Central de CQRS: Comandos y Consultas

Para resolver la fricción generada por los modelos únicos, surge el patrón CQRS (_Command Query Responsibility Segregation_), que se traduce como la Segregación de Responsabilidades entre Comandos y Consultas. El principio fundamental de CQRS es simple, aunque tiene consecuencias arquitectónicas profundas: las operaciones que modifican el estado del sistema deben estar estrictamente separadas de las operaciones que leen el estado del sistema.

Esta separación se materializa dividiendo el modelo conceptual en dos mitades distintas:

1. **Comandos (_Commands_):** representan la intención de realizar una acción que mutará el estado del sistema. Un comando es imperativo (por ejemplo, `CrearPedidoCommand`, `ActualizarDireccionClienteCommand`). Los comandos encapsulan todos los datos necesarios para ejecutar la acción, pero nunca devuelven datos del dominio. Su única respuesta debe ser la confirmación de éxito, un identificador generado o, en caso de fallo, una excepción o un resultado de error. Los comandos se procesan a través del modelo de dominio rico, aplicando todas las reglas de negocio.
2. **Consultas (_Queries_):** representan una solicitud de información. Una consulta es idempotente y no produce efectos secundarios; es decir, ejecutarla una o muchas veces no altera el estado del sistema. Las consultas (por ejemplo, `ObtenerDetallesPedidoQuery`, `ListarClientesActivosQuery`) devuelven DTOs diseñados específicamente para la vista que los solicita. Las consultas eluden por completo el modelo de dominio rico y acceden a los datos de la forma más directa y rápida posible.

Al separar estas dos responsabilidades, eliminamos la necesidad de encontrar un compromiso entre un modelo seguro para la escritura y un modelo rápido para la lectura.

### 1.3. Reducción de Complejidad Arquitectónica

A primera vista, podría parecer que dividir el sistema en dos modelos duplica el trabajo y aumenta la complejidad. Sin embargo, en dominios complejos, CQRS en realidad reduce la complejidad arquitectónica global al aplicar el principio de divide y vencerás.

En un modelo unificado, el código de acceso a datos y la lógica de negocio se entrelazan en un intento de satisfacer requisitos contradictorios. Los repositorios se llenan de métodos específicos para vistas (`GetCustomerWithRecentOrdersAndPreferences`), y las entidades adquieren dependencias o propiedades calculadas que ensucian su propósito original.

Con CQRS, la complejidad se aísla. El lado de escritura (comandos) se vuelve muy enfocado. No hay necesidad de preocuparse por cómo se mostrarán los datos; el único enfoque es proteger los invariantes del negocio. El código se vuelve más limpio, más fácil de probar y puramente orientado al comportamiento.

Por otro lado, el lado de lectura (consultas) se simplifica. Al no tener que pasar por las entidades del dominio, podemos utilizar tecnologías de acceso a datos más ligeras y directas. En lugar de lidiar con el seguimiento de cambios (_Change Tracking_) de EF Core 10, podemos ejecutar consultas SQL puras utilizando micro-ORMs como Dapper, mapeando los resultados directamente a los DTOs que la interfaz de usuario necesita. Esta separación de preocupaciones hace que el código sea mucho más mantenible a largo plazo, ya que los cambios en los requisitos de la interfaz de usuario no obligan a tocar la lógica de negocio central.

## 2. Beneficios, Modelos Optimizados y Evaluación de CQRS

### 2.1. Asimetría entre Lectura y Escritura

Uno de los impulsores más fuertes para adoptar CQRS es la asimetría entre las operaciones de lectura y escritura que presentan muchos sistemas. En un entorno real, la proporción entre lecturas y escrituras rara vez es de 1:1.

Pensemos en una plataforma de comercio electrónico. Por cada compra (escritura), muchos usuarios están navegando por el catálogo de productos, buscando artículos, filtrando por categorías y viendo detalles de productos (lecturas). Las lecturas pueden superar a las escrituras en varios órdenes de magnitud; la proporción real de cada sistema se obtiene de sus métricas.

Si utilizamos un modelo unificado y una única base de datos, estamos obligados a escalar todo el sistema de forma simétrica. Si el cuello de botella está en las lecturas del catálogo, tendremos que escalar la base de datos completa, asumiendo costes de infraestructura innecesarios para el lado de escritura, que no requería más recursos.

CQRS permite escalar ambos lados de forma independiente. Si las lecturas son el problema, podemos añadir más instancias del servicio de consultas, implementar cachés agresivas o incluso replicar la base de datos de lectura en múltiples nodos geográficos. Mientras tanto, el servicio de comandos, que maneja un volumen mucho menor de tráfico pero requiere alta consistencia transaccional, puede mantenerse en una infraestructura más modesta y controlada. Esta capacidad de escalar asimétricamente es una de las razones principales para adoptar el patrón.

### 2.2. Modelos de Datos Optimizados para cada Operación

La separación conceptual de CQRS habilita una ventaja técnica aún mayor: la separación física de los almacenes de datos. Aunque CQRS puede implementarse sobre una única base de datos relacional (usando diferentes esquemas o simplemente diferentes enfoques de acceso a datos), su máximo potencial se alcanza cuando cada lado utiliza el modelo de almacenamiento que mejor se adapta a sus necesidades.

**El Modelo de Escritura (_Write Model_):** este modelo está diseñado para garantizar la consistencia transaccional y la integridad de los datos. Suele implementarse utilizando bases de datos relacionales (SQL Server, PostgreSQL) altamente normalizadas, en la 3ª Forma Normal. La normalización evita la duplicación de datos y anomalías de actualización. Aquí EF Core 10 encaja bien, gestionando las transacciones, el mapeo objeto-relacional y asegurando que las operaciones del dominio se persistan de forma atómica.

**El Modelo de Lectura (_Read Model_):** este modelo está diseñado exclusivamente para la velocidad de consulta. Dado que los datos se leen mucho más a menudo de lo que se escriben, tiene sentido pre-calcular y desnormalizar la información. En lugar de ejecutar complejas sentencias `JOIN` en cada petición del usuario, el modelo de lectura almacena los datos exactamente en la estructura que la vista necesita. Esto permite utilizar bases de datos NoSQL orientadas a documentos (como MongoDB o Cosmos DB), motores de búsqueda (como Elasticsearch) o tablas SQL completamente desnormalizadas consultadas mediante Dapper. Cuando el usuario pulsa un botón para ver un informe, el sistema simplemente recupera un documento pre-ensamblado, sin calcular nada en ese momento.

La sincronización entre el modelo de escritura y el modelo de lectura se realiza típicamente mediante eventos de dominio y comunicación asíncrona, un concepto que se explorará en profundidad en la sección de Event Sourcing y que se apoya en la mensajería vista en el tema 7.

### 2.3. Cuándo Adoptar CQRS y Cuándo es Sobreingeniería

A pesar de sus beneficios, CQRS no es una bala de plata. Aplicar este patrón indiscriminadamente es un error arquitectónico frecuente y costoso. CQRS introduce complejidad accidental: requiere mantener dos modelos conceptuales, gestionar la sincronización de datos (a menudo lidiando con consistencia eventual) y escribir más código repetitivo (_boilerplate_) para definir comandos, consultas y sus respectivos manejadores.

**Cuándo NO usar CQRS (Sobreingeniería):**

- **Aplicaciones CRUD simples:** si el sistema es esencialmente un panel de administración (_backoffice_) donde los usuarios simplemente rellenan formularios que se guardan directamente en tablas de base de datos sin lógica de negocio compleja, CQRS es una pérdida de tiempo y costes.
- **Dominios anémicos:** si no hay reglas de negocio complejas que proteger y la validación se limita a comprobar que un campo no esté vacío, un modelo unificado es más que suficiente.
- **Bajo volumen de usuarios/datos:** si el sistema no enfrenta problemas de rendimiento o escalabilidad, la separación física de modelos no aportará un valor que justifique su coste de mantenimiento.

**Cuándo SÍ adoptar CQRS:**

- **Dominios colaborativos complejos:** cuando múltiples usuarios intentan modificar los mismos datos simultáneamente y las reglas de negocio son intrincadas.
- **Alta asimetría de escalabilidad:** cuando las lecturas superan ampliamente a las escrituras y necesitan escalar de forma independiente.
- **Vistas de datos muy dispares:** cuando la interfaz de usuario requiere mostrar información agregada de múltiples entidades que resulta prohibitivamente lenta de consultar a través de un modelo relacional normalizado.
- **Como paso previo a Event Sourcing:** CQRS es prácticamente imprescindible para implementar Event Sourcing (apartado 4.1).

La evaluación debe ser pragmática. Es perfectamente válido aplicar CQRS solo en un contexto delimitado (_Bounded Context_) específico de la aplicación que requiera estas características, manteniendo un enfoque CRUD tradicional en el resto del sistema.

## 3. Fundamentos de Event Sourcing

### 3.1. El Cambio de Paradigma: Estado vs. Secuencia de Eventos

En la persistencia tradicional, las bases de datos almacenan el estado actual de una entidad. Si un cliente cambia su dirección, la fila correspondiente en la tabla `Clientes` se actualiza mediante una sentencia `UPDATE`. La dirección anterior se sobrescribe y se pierde para siempre, a menos que se hayan implementado mecanismos explícitos y a menudo engorrosos de tablas de histórico o logs de auditoría.

Event Sourcing propone un cambio de paradigma radical: no almacenar el estado actual, sino almacenar la secuencia completa de eventos que llevaron a ese estado.

Imaginemos una cuenta bancaria. En un modelo tradicional, la base de datos almacena el saldo actual: `Saldo = 1500€`. Si ingresamos 500€, el sistema actualiza el registro a `Saldo = 2000€`. En Event Sourcing, la base de datos no tiene una columna "Saldo". En su lugar, almacena una lista inmutable de hechos históricos:

1. `CuentaCreada` (Saldo inicial: 0€)
2. `DepositoRealizado` (Importe: 1500€)
3. `DepositoRealizado` (Importe: 500€)

Para conocer el saldo actual, el sistema recupera todos los eventos del _stream_ (la secuencia de eventos de esa cuenta) desde el primero y los reproduce (reaplica) en orden en memoria. El estado actual es, matemáticamente hablando, un _left fold_ (reducción por la izquierda) de los eventos pasados. En C# se expresa con `Aggregate` de LINQ (los tipos de evento se definen en el apartado 5.2):

```csharp
decimal saldo = eventos.Aggregate(0m, (acumulado, evento) => evento switch
{
    DineroDepositadoEvent e => acumulado + e.Importe,
    DineroRetiradoEvent e   => acumulado - e.Importe,
    _                       => acumulado   // CuentaCreadaEvent no cambia el saldo
});
// Con los tres eventos del ejemplo: 0 + 1500 + 500 = 2000
```

Este almacén de eventos (_Event Store_) actúa como la fuente de verdad del sistema. Las escrituras en el almacén se limitan a añadir eventos al final del stream (_append_, un `INSERT` en una base de datos relacional); sobre los eventos nunca se ejecutan `UPDATE` ni `DELETE`. Los eventos son inmutables; una vez que algo ha ocurrido, no se puede borrar de la historia. Si se comete un error, se debe emitir un nuevo evento de compensación (por ejemplo, `CargoRevertido`).

### 3.2. Anatomía de un Evento de Dominio

Para que Event Sourcing funcione correctamente, los eventos deben diseñarse con precisión. Un evento de dominio representa un hecho que ya ha ocurrido en el sistema y que es relevante para el negocio.

Características fundamentales de un evento de dominio:

- **Verbo en pasado:** el nombre del evento debe reflejar que es un hecho consumado. `PedidoCreado`, `ArticuloAñadidoAlCarrito`, `DireccionActualizada`. Nunca `CrearPedido` (eso es un comando).
- **Inmutabilidad:** una vez instanciado y persistido, un evento no puede ser modificado bajo ninguna circunstancia. En C# se modela con tipos `record` posicionales, cuyas propiedades son de solo inicialización (`init`).
- **Autocontenido:** el evento debe contener toda la información necesaria para describir lo que ocurrió, sin necesidad de consultar fuentes externas. Si el precio de un producto cambió, el evento `PrecioProductoActualizado` debe contener tanto el precio antiguo como el nuevo, o al menos el nuevo precio y el identificador del producto.
- **Metadatos:** además de los datos del negocio (_Payload_), un evento suele incluir metadatos para la infraestructura: un identificador único del evento, el identificador del agregado al que pertenece, un número de versión o secuencia dentro de su stream, y la marca de tiempo (_timestamp_) en la que ocurrió.

```csharp
// Evento de negocio: pasado, inmutable y autocontenido
public record PrecioProductoActualizado(
    Guid ProductoId, decimal PrecioAnterior, decimal PrecioNuevo, DateTime OccurredOn);

// El almacén lo guarda con sus metadatos de infraestructura (apartado 5.3):
// StreamId = ProductoId, Version = posición en el stream, tipo del evento y fecha
```

El diseño cuidadoso de estos eventos es vital, ya que se convertirán en el contrato histórico de la aplicación. Cambiar la estructura de un evento en el futuro requiere estrategias de versionado de eventos (_Upcasting_), lo cual añade complejidad.

### 3.3. Ventajas Clave: Trazabilidad, Auditoría y Reconstrucción

Adoptar Event Sourcing introduce una complejidad técnica notable, pero a cambio ofrece beneficios claros en sistemas donde la información histórica es tan valiosa como el estado actual.

1. **Auditoría integrada en el modelo:** en sistemas financieros, legales o de salud, saber quién hizo qué y cuándo es un requisito legal. Con Event Sourcing, el log de auditoría no es un añadido secundario que pueda fallar o desincronizarse; el log de auditoría es la base de datos. Dentro del modelo, el estado solo cambia añadiendo un evento, por lo que todo cambio deja rastro.
2. **Trazabilidad y Depuración (_Time Travel_):** dado que el estado se calcula reproduciendo eventos, los desarrolladores pueden reconstruir el estado exacto del sistema en cualquier punto del pasado. Si un usuario reporta un error que ocurrió el martes a las 15:00, el equipo técnico puede cargar los eventos hasta las 14:59 y depurar el sistema paso a paso para ver exactamente qué evento provocó el fallo. Esto ayuda con el clásico problema de "en mi ordenador no pasa" causado por estados de base de datos imposibles de reproducir.
3. **Reconstrucción y Flexibilidad Futura:** esta es quizás la ventaja estratégica más potente. Al almacenar la intención original (el evento) en lugar del resultado final (el estado), el sistema está preparado para responder a requisitos futuros imprevistos. Si dentro de dos años el departamento de marketing solicita un informe sobre cuántas veces los usuarios añaden y luego eliminan un producto específico del carrito antes de comprar, en un sistema CRUD tradicional esa información se habría perdido (los `DELETE` borraron el rastro). Con Event Sourcing, todos los eventos `ArticuloAñadido` y `ArticuloEliminado` están en el Event Store. Solo es necesario crear un nuevo proyector que lea el histórico desde el día cero y genere el nuevo informe.

## 4. Proyecciones y Modelos de Lectura en Event Sourcing

### 4.1. El Desafío de Consultar un Almacén de Eventos

Si bien Event Sourcing es excepcional para la escritura y la auditoría, presenta un problema crítico para la lectura. Un Event Store está optimizado para añadir eventos al final de un flujo (_stream_) y para recuperar todos los eventos de un identificador específico (por ejemplo, "dame todos los eventos del Pedido 123").

Sin embargo, un Event Store no sirve para responder a consultas transversales. Si la interfaz de usuario necesita mostrar "una lista de todos los pedidos pendientes de envío creados en los últimos 7 días, ordenados por importe", el Event Store no puede resolverlo. Para responder a esa pregunta, el sistema tendría que cargar absolutamente todos los eventos de todos los pedidos de la historia, reconstruir todos los pedidos en memoria, y luego filtrarlos y ordenarlos. Con un volumen de eventos real, esto es inviable en cada petición.

Es aquí donde Event Sourcing hace que el patrón CQRS deje de ser una opción y se convierta en una necesidad. No podemos leer del modelo de escritura (el Event Store); necesitamos modelos de lectura dedicados.

### 4.2. Concepto de Proyecciones

El mecanismo para crear y mantener estos modelos de lectura se denomina **Proyección**. Una proyección es un componente de software que actúa como un observador (_listener_) del Event Store. Su responsabilidad es escuchar los eventos a medida que ocurren, interpretar su significado y actualizar uno o varios modelos de lectura optimizados.

El proceso funciona de la siguiente manera:

1. Un comando genera un evento (ej. `ClienteRegistrado`).
2. El evento se guarda en el Event Store.
3. La proyección detecta el nuevo evento.
4. La proyección ejecuta una lógica específica: "Cuando reciba `ClienteRegistrado`, haré un `INSERT` en la tabla SQL `Vista_ClientesActivos`".
5. Cuando la interfaz de usuario necesita la lista de clientes, consulta directamente la tabla `Vista_ClientesActivos` con una consulta sencilla.

Las proyecciones permiten tener múltiples vistas de los mismos datos. Un mismo evento `PedidoPagado` puede ser procesado por:

- Una proyección que actualiza el estado del pedido en una base de datos relacional para el panel de control del usuario.
- Una proyección que incrementa un contador en Redis para las métricas de ventas en tiempo real.
- Una proyección que indexa el documento en Elasticsearch para permitir búsquedas de texto completo.

Si una proyección se corrompe, o si los requisitos de la vista cambian, la vista se puede reconstruir: se vacía la tabla de lectura, se reinicia el punto de control de la proyección al principio del Event Store y se reproducen todos los eventos históricos. Es un proceso posible, pero no trivial: exige proyecciones idempotentes y un plan para el tiempo que dure (apartado 5.5).

### 4.3. Sincronía vs. Asincronía en la Generación de Modelos

La actualización de los modelos de lectura a través de proyecciones introduce un concepto arquitectónico fundamental: la **consistencia eventual**.

En la mayoría de las implementaciones robustas, las proyecciones se ejecutan de forma asíncrona. El hilo de ejecución que procesa el comando y guarda el evento en el Event Store retorna el control al usuario inmediatamente después de la persistencia. Posteriormente, un proceso en segundo plano (a menudo utilizando un bus de mensajes o un mecanismo de suscripción continua al Event Store) recoge el evento y actualiza el modelo de lectura. Estos mecanismos entregan cada evento al menos una vez, así que la proyección debe tolerar duplicados (apartado 5.5).

Esto significa que existe una ventana de tiempo, cuya duración depende de la carga y de la infraestructura, durante la cual el modelo de escritura y el modelo de lectura están desincronizados. Si un usuario actualiza su perfil y recarga la página inmediatamente, podría ver los datos antiguos.

Este comportamiento debe ser gestionado a nivel de experiencia de usuario (UX), por ejemplo, simulando la actualización en la interfaz de usuario de forma optimista, o utilizando técnicas de sondeo (_polling_) o WebSockets para notificar al cliente cuando el modelo de lectura ha sido actualizado.

Aunque es posible implementar proyecciones síncronas (actualizando el Event Store y el modelo de lectura en la misma transacción de base de datos), esto acopla fuertemente ambos lados, reduce el rendimiento de escritura y elimina la capacidad de escalar los almacenes de datos de forma independiente, perdiendo gran parte de los beneficios de CQRS.

## 5. Implementación Conceptual y Práctica en .NET 10

A continuación, materializaremos estos conceptos mediante ejemplos prácticos utilizando C# y las características modernas de .NET 10.

Paquetes NuGet: `Dapper` y `Microsoft.Data.SqlClient` para los modelos de lectura. Los ejemplos suponen un proyecto `Microsoft.NET.Sdk.Web` con `ImplicitUsings` activado y reutilizan la factoría `IDbConnectionFactory` del tema 9 (`GetReadConnection()` para consultas, `GetWriteConnection()` para escrituras).

### 5.1. Estructuración de Comandos y Consultas (Ejemplo Práctico)

Para implementar CQRS, definiremos interfaces claras que separen la intención de mutación de la intención de lectura. Utilizaremos `record` de C# para garantizar la inmutabilidad de los mensajes.

CQRS no exige ninguna biblioteca. Es habitual verlo con MediatR, pero desde la versión 13 (julio de 2025) MediatR se distribuye con licencia dual: comercial o RPL 1.5. Hay una edición Community gratuita solo para determinados casos (empresas pequeñas, organizaciones sin ánimo de lucro, uso educativo o entornos que no son de producción). Antes de adoptarlo hay que revisar si la organización cumple esas condiciones. Las interfaces propias que siguen son suficientes para aplicar el patrón.

```csharp
using System.ComponentModel.DataAnnotations;
using Dapper;

// 1. Interfaces base propias (sin dependencias externas)
public interface ICommand { }
public interface IQuery<TResponse> { }

public interface ICommandHandler<in TCommand> where TCommand : ICommand
{
    Task HandleAsync(TCommand command, CancellationToken cancellationToken);
}

public interface IQueryHandler<in TQuery, TResponse> where TQuery : IQuery<TResponse>
{
    Task<TResponse> HandleAsync(TQuery query, CancellationToken cancellationToken);
}

// 2. Lado de ESCRITURA (Comandos)
// El comando encapsula la intención. No devuelve datos del dominio.
public record RegistrarProductoCommand(
    Guid ProductoId,
    [Required, StringLength(100)] string Nombre,
    [Range(0.01, 1_000_000)] decimal PrecioBase) : ICommand;

// Modelo de escritura mínimo (en un proyecto real, el agregado del tema 3 persistido con EF Core)
public class Producto(Guid id, string nombre, decimal precioBase)
{
    public Guid Id { get; } = id;
    public string Nombre { get; private set; } = nombre;
    public decimal PrecioBase { get; private set; } = precioBase;
}

public interface IProductoWriteRepository
{
    Task AddAsync(Producto producto, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// El manejador aplica las reglas de negocio y persiste el estado.
public class RegistrarProductoCommandHandler(IProductoWriteRepository repository)
    : ICommandHandler<RegistrarProductoCommand>
{
    public async Task HandleAsync(RegistrarProductoCommand command, CancellationToken cancellationToken)
    {
        // Regla de negocio: el precio debe ser mayor que cero. Se comprueba aquí aunque la API
        // ya valide, porque el manejador puede invocarse desde otros puntos.
        if (command.PrecioBase <= 0)
            throw new ArgumentException("El precio debe ser mayor que cero.", nameof(command));

        var producto = new Producto(command.ProductoId, command.Nombre, command.PrecioBase);

        await repository.AddAsync(producto, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
    }
}

// 3. Lado de LECTURA (Consultas)
// DTO plano para la vista. El precio viaja como decimal: darle formato
// (símbolo de moneda, separadores) es responsabilidad de quien lo muestra.
public record ProductoCatalogoDto(Guid Id, string Nombre, decimal PrecioBase);

// La consulta puede no encontrar el producto: devuelve un DTO anulable
public record ObtenerProductoCatalogoQuery(Guid ProductoId) : IQuery<ProductoCatalogoDto?>;

// El manejador accede directamente a los datos, sin pasar por el dominio
public class ObtenerProductoCatalogoQueryHandler(IDbConnectionFactory connectionFactory)
    : IQueryHandler<ObtenerProductoCatalogoQuery, ProductoCatalogoDto?>
{
    public async Task<ProductoCatalogoDto?> HandleAsync(
        ObtenerProductoCatalogoQuery query, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT Id, Nombre, PrecioBase
            FROM Vista_CatalogoProductos
            WHERE Id = @ProductoId
            """;

        using var connection = connectionFactory.GetReadConnection();
        return await connection.QuerySingleOrDefaultAsync<ProductoCatalogoDto>(
            new CommandDefinition(sql, new { query.ProductoId }, cancellationToken: cancellationToken));
    }
}
```

**Registro y exposición en la API (`Program.cs`):**

```csharp
var builder = WebApplication.CreateBuilder(args);

// Novedad de ASP.NET Core 10: validación de Minimal APIs con los atributos de DataAnnotations.
// Si el cuerpo no cumple [Required], [StringLength] o [Range], responde 400 con los errores.
builder.Services.AddValidation();

builder.Services.AddSingleton<IDbConnectionFactory, SqlDbConnectionFactory>();
builder.Services.AddScoped<IProductoWriteRepository, ProductoWriteRepository>(); // implementación con EF Core
builder.Services.AddScoped<ICommandHandler<RegistrarProductoCommand>, RegistrarProductoCommandHandler>();
builder.Services.AddScoped<IQueryHandler<ObtenerProductoCatalogoQuery, ProductoCatalogoDto?>,
                           ObtenerProductoCatalogoQueryHandler>();

var app = builder.Build();

// Comando: responde con la ubicación y el identificador, no con el producto
app.MapPost("/productos", async (RegistrarProductoCommand command,
    ICommandHandler<RegistrarProductoCommand> handler, CancellationToken ct) =>
{
    await handler.HandleAsync(command, ct);
    return Results.Created($"/productos/{command.ProductoId}", new { command.ProductoId });
});

// Consulta: devuelve el DTO o 404
app.MapGet("/productos/{id:guid}", async (Guid id,
    IQueryHandler<ObtenerProductoCatalogoQuery, ProductoCatalogoDto?> handler, CancellationToken ct) =>
    await handler.HandleAsync(new ObtenerProductoCatalogoQuery(id), ct) is { } dto
        ? Results.Ok(dto)
        : Results.NotFound());

app.Run();
```

En este ejemplo se ve claramente la separación. El `RegistrarProductoCommandHandler` se centra en las reglas de negocio y utiliza un repositorio orientado al dominio. Por el contrario, el `ObtenerProductoCatalogoQueryHandler` ignora por completo la entidad `Producto`, se conecta a la réplica de lectura y mapea el resultado a un DTO plano. Cada manejador se registra por su interfaz, de modo que el endpoint depende del contrato y no de la implementación.

### 5.2. Implementación de un Flujo de Event Sourcing (Ejemplo Práctico)

Para implementar Event Sourcing, la entidad de dominio (Agregado) no expone propiedades con setters públicos. En su lugar, expone métodos que validan la acción y, si es exitosa, generan un evento. El estado interno solo se modifica al aplicar (reproducir) dicho evento.

```csharp
// 1. Definición de Eventos de Dominio (inmutables, en pasado)
public abstract record DomainEvent(Guid AggregateId, DateTime OccurredOn);

public record CuentaCreadaEvent(Guid AggregateId, DateTime OccurredOn, string Titular)
    : DomainEvent(AggregateId, OccurredOn);

public record DineroDepositadoEvent(Guid AggregateId, DateTime OccurredOn, decimal Importe)
    : DomainEvent(AggregateId, OccurredOn);

public record DineroRetiradoEvent(Guid AggregateId, DateTime OccurredOn, decimal Importe)
    : DomainEvent(AggregateId, OccurredOn);

// 2. Clase Base para Agregados con Event Sourcing
public abstract class EventSourcedAggregate
{
    public Guid Id { get; protected set; }

    // Número de eventos ya guardados en el almacén: es la "versión esperada" al guardar
    public int Version { get; private set; }

    private readonly List<DomainEvent> _uncommittedEvents = [];

    // Eventos nuevos que aún no se han guardado
    public IReadOnlyList<DomainEvent> GetUncommittedEvents() => _uncommittedEvents.AsReadOnly();

    // Se llama tras guardar con éxito: los eventos nuevos pasan a contar en la versión
    public void MarkCommitted()
    {
        Version += _uncommittedEvents.Count;
        _uncommittedEvents.Clear();
    }

    // Aplica el evento al estado y lo registra como nuevo
    protected void RaiseEvent(DomainEvent @event)
    {
        ApplyEvent(@event);
        _uncommittedEvents.Add(@event);
    }

    // Reconstruye el estado a partir del historial (al cargar desde el Event Store)
    public void LoadFromHistory(IEnumerable<DomainEvent> history)
    {
        foreach (var @event in history)
        {
            ApplyEvent(@event);
            Version++;
        }
    }

    // Usado al partir de una instantánea (apartado 5.4)
    protected void RestoreVersion(int version) => Version = version;

    protected abstract void ApplyEvent(DomainEvent @event);
}

// 3. Implementación del Agregado Concreto
public class CuentaBancaria : EventSourcedAggregate
{
    // El estado interno. No hay setters públicos.
    public string Titular { get; private set; } = string.Empty;
    public decimal Saldo { get; private set; }

    // Constructor privado para reconstrucción: no genera eventos
    private CuentaBancaria() { }

    // Constructor público que actúa como comando de creación
    public CuentaBancaria(Guid id, string titular)
    {
        if (string.IsNullOrWhiteSpace(titular))
            throw new ArgumentException("Titular requerido", nameof(titular));

        // En lugar de asignar el estado, emitimos el evento
        RaiseEvent(new CuentaCreadaEvent(id, DateTime.UtcNow, titular));
    }

    public static CuentaBancaria FromHistory(IEnumerable<DomainEvent> history)
    {
        var cuenta = new CuentaBancaria();
        cuenta.LoadFromHistory(history);
        return cuenta;
    }

    // Métodos de negocio: validan con el estado actual y emiten el evento
    public void Depositar(decimal importe)
    {
        if (importe <= 0) throw new ArgumentException("El importe debe ser positivo", nameof(importe));
        RaiseEvent(new DineroDepositadoEvent(Id, DateTime.UtcNow, importe));
    }

    public void Retirar(decimal importe)
    {
        if (importe <= 0) throw new ArgumentException("El importe debe ser positivo", nameof(importe));
        if (importe > Saldo) throw new InvalidOperationException("Saldo insuficiente");
        RaiseEvent(new DineroRetiradoEvent(Id, DateTime.UtcNow, importe));
    }

    // El ÚNICO lugar donde el estado muta. Se usa al crear eventos nuevos y al reconstruir.
    protected override void ApplyEvent(DomainEvent @event)
    {
        switch (@event)
        {
            case CuentaCreadaEvent e:
                Id = e.AggregateId;
                Titular = e.Titular;
                Saldo = 0;
                break;
            case DineroDepositadoEvent e:
                Saldo += e.Importe;
                break;
            case DineroRetiradoEvent e:
                Saldo -= e.Importe;
                break;
        }
    }
}
```

En este diseño, si llamamos a `cuenta.Depositar(100)`, la propiedad `Saldo` no se actualiza directamente. El método valida la regla (importe > 0) y llama a `RaiseEvent`. Este método invoca a `ApplyEvent`, donde el `switch` detecta el tipo de evento e incrementa el saldo, y finalmente añade el evento a `_uncommittedEvents`. El manejador del comando tomará esa lista y la guardará en el Event Store (apartado 5.3).

Dos reglas importantes:

- **Las validaciones van en los métodos de negocio, nunca en `ApplyEvent`.** Un evento del historial es un hecho que ya ocurrió: si `ApplyEvent` lanzara una excepción, el agregado dejaría de poder cargarse.
- **`Version` cuenta solo los eventos guardados.** Tras cargar tres eventos y llamar a `Depositar`, `Version` sigue valiendo 3 y hay un evento pendiente. Ese 3 es la versión esperada que se envía al almacén; tras guardar, `MarkCommitted()` la deja en 4.

### 5.3. Almacén de Eventos y Concurrencia Optimista (Ejemplo Práctico)

Un almacén de eventos guarda, por cada agregado, un _stream_: la lista ordenada de sus eventos, numerados desde 1. Su contrato mínimo tiene dos operaciones: leer un stream (entero o a partir de una versión) y añadir eventos al final indicando la versión esperada.

La versión esperada es el mecanismo de concurrencia optimista: si dos peticiones cargan la misma cuenta en la versión 3 y ambas intentan guardar, la primera deja el stream en la versión 4 y la segunda, que sigue esperando un 3, recibe un error de concurrencia en lugar de sobrescribir un historial que no ha visto. El manejador puede entonces recargar el agregado y repetir la operación (unas pocas veces) o responder con `409 Conflict`.

```csharp
// Evento tal como lo guarda y lo entrega el almacén: con su stream y su número de versión
public record StoredEvent(Guid StreamId, int Version, DomainEvent Data);

public class ConcurrencyException(Guid streamId, int expected, int actual)
    : Exception($"Stream {streamId}: versión esperada {expected}, versión actual {actual}.");

public interface IEventStore
{
    // Devuelve los eventos con versión mayor que fromVersion (0 = el stream completo)
    Task<IReadOnlyList<StoredEvent>> LoadAsync(Guid streamId, int fromVersion, CancellationToken ct);

    // Añade los eventos si la versión actual del stream coincide con expectedVersion
    Task AppendAsync(Guid streamId, int expectedVersion,
                     IReadOnlyList<DomainEvent> events, CancellationToken ct);
}

// Implementación en memoria: sirve para pruebas y para entender el contrato
public class InMemoryEventStore : IEventStore
{
    private readonly Dictionary<Guid, List<StoredEvent>> _streams = [];
    private readonly Lock _lock = new();   // System.Threading.Lock, disponible desde .NET 9

    public Task<IReadOnlyList<StoredEvent>> LoadAsync(Guid streamId, int fromVersion, CancellationToken ct)
    {
        lock (_lock)
        {
            IReadOnlyList<StoredEvent> result = _streams.TryGetValue(streamId, out var stream)
                ? stream.Where(e => e.Version > fromVersion).ToList()
                : [];
            return Task.FromResult(result);
        }
    }

    public Task AppendAsync(Guid streamId, int expectedVersion,
                            IReadOnlyList<DomainEvent> events, CancellationToken ct)
    {
        lock (_lock)
        {
            int actual = _streams.TryGetValue(streamId, out var stream) ? stream.Count : 0;
            if (actual != expectedVersion)
                throw new ConcurrencyException(streamId, expectedVersion, actual);

            if (stream is null)
            {
                stream = [];
                _streams[streamId] = stream;
            }
            foreach (var e in events)
                stream.Add(new StoredEvent(streamId, stream.Count + 1, e));
        }
        return Task.CompletedTask;
    }
}
```

El manejador de un comando con Event Sourcing sigue siempre los mismos pasos: cargar el stream, reconstruir el agregado, ejecutar el método de negocio y guardar los eventos nuevos con la versión cargada.

```csharp
public record DepositarDineroCommand(Guid CuentaId, decimal Importe) : ICommand;

public class DepositarDineroCommandHandler(IEventStore store) : ICommandHandler<DepositarDineroCommand>
{
    public async Task HandleAsync(DepositarDineroCommand command, CancellationToken ct)
    {
        var history = await store.LoadAsync(command.CuentaId, fromVersion: 0, ct);
        if (history.Count == 0)
            throw new KeyNotFoundException($"La cuenta {command.CuentaId} no existe.");

        var cuenta = CuentaBancaria.FromHistory(history.Select(e => e.Data));
        cuenta.Depositar(command.Importe);

        // Si otro proceso añadió eventos después de nuestra lectura, lanza ConcurrencyException
        await store.AppendAsync(command.CuentaId, cuenta.Version, cuenta.GetUncommittedEvents(), ct);
        cuenta.MarkCommitted();
    }
}
```

Para crear una cuenta nueva se usa la versión esperada 0: si ya existe un stream con ese identificador, el almacén lo rechaza.

En la API, cada excepción se traduce a un código de estado: `KeyNotFoundException` a `404 Not Found`, `ConcurrencyException` a `409 Conflict` y las reglas de negocio incumplidas (`ArgumentException`, `InvalidOperationException`) a `400 Bad Request`. Una forma sencilla es envolver la llamada al manejador en un `try/catch` dentro del endpoint y devolver `Results.NotFound()`, `Results.Conflict()` o `Results.BadRequest(...)` según el tipo capturado. El almacén en memoria debe registrarse como singleton (`AddSingleton<IEventStore, InMemoryEventStore>()`): con otro ciclo de vida cada petición tendría su propio almacén vacío.

En una base de datos relacional, la misma garantía se obtiene con una clave primaria compuesta por el stream y la versión. Si dos procesos intentan insertar la versión 4 del mismo stream, el segundo `INSERT` falla por clave duplicada, y la aplicación traduce ese error a `ConcurrencyException`:

```sql
CREATE TABLE Events (
    StreamId   uniqueidentifier NOT NULL,
    Version    int              NOT NULL,
    EventType  nvarchar(200)    NOT NULL,   -- nombre del tipo, para deserializar
    Data       nvarchar(max)    NOT NULL,   -- evento serializado en JSON
    OccurredOn datetime2        NOT NULL,
    CONSTRAINT PK_Events PRIMARY KEY (StreamId, Version)
);
```

**Almacenes especializados.** En producción es habitual no escribir el almacén a mano:

- **Marten** (biblioteca .NET sobre PostgreSQL) ofrece `session.Events.StartStream(...)` para crear un stream, `session.Events.Append(...)` para añadir eventos (con una sobrecarga que recibe la versión esperada) y `FetchForWriting`, que carga el agregado y aplica la concurrencia optimista al guardar. También incluye proyecciones y snapshots.
- **KurrentDB** (el nuevo nombre de EventStoreDB) es una base de datos dedicada a eventos. Su cliente .NET permite indicar, al añadir eventos a un stream, el estado o la revisión que se espera encontrar, y ofrece suscripciones para alimentar proyecciones.

### 5.4. Instantáneas (Snapshots)

Reproducir el stream completo cada vez es sencillo, pero un agregado con un historial largo tarda más en cargarse. Una instantánea guarda el estado del agregado en una versión concreta. Para cargarlo se lee la última instantánea y solo los eventos posteriores a su versión. Por ejemplo, con un stream de 250 eventos y una instantánea en la versión 200, se leen los eventos 201 a 250.

```csharp
public record CuentaSnapshot(Guid CuentaId, int Version, string Titular, decimal Saldo);

// Dentro de CuentaBancaria
public CuentaSnapshot ToSnapshot() => new(Id, Version, Titular, Saldo);

public static CuentaBancaria FromSnapshot(CuentaSnapshot snapshot, IEnumerable<DomainEvent> laterEvents)
{
    var cuenta = new CuentaBancaria { Id = snapshot.CuentaId, Titular = snapshot.Titular, Saldo = snapshot.Saldo };
    cuenta.RestoreVersion(snapshot.Version);
    cuenta.LoadFromHistory(laterEvents);   // Version sigue contando desde la instantánea
    return cuenta;
}

// Carga en el manejador:
// var snapshot = await snapshots.GetLatestAsync(cuentaId, ct);       // puede ser null
// var events   = await store.LoadAsync(cuentaId, snapshot?.Version ?? 0, ct);
// var cuenta   = snapshot is null
//     ? CuentaBancaria.FromHistory(events.Select(e => e.Data))
//     : CuentaBancaria.FromSnapshot(snapshot, events.Select(e => e.Data));
```

Criterios para usarlas:

- Son una optimización, no la fuente de verdad: si se borran, el agregado se sigue pudiendo reconstruir desde los eventos.
- Se generan cada cierto número de eventos o de forma periódica, y solo cuando la carga completa se ha medido como un problema.
- Si cambia la forma del estado (se añade un campo, cambia una regla de `ApplyEvent`), las instantáneas antiguas se descartan y se regeneran.

### 5.5. Construcción de una Proyección de Lectura Idempotente (Ejemplo Práctico)

Una vez que los eventos están en el Event Store, un proceso asíncrono los entrega a la proyección, que actualiza una tabla relacional pensada para consultas. Ese proceso (una suscripción al almacén, un bus de mensajes o una bandeja de salida como la del tema 9) entrega al menos una vez: un evento puede llegar repetido. Una proyección que hiciera `SET SaldoActual = SaldoActual + @Importe` sin más sumaría dos veces el mismo depósito.

La solución es que la vista guarde la última versión aplicada de cada stream y que cada evento solo se aplique si es exactamente el siguiente:

```sql
CREATE TABLE Vista_CuentasBancarias (
    Id                  uniqueidentifier PRIMARY KEY,
    Titular             nvarchar(200)    NOT NULL,
    SaldoActual         decimal(18,2)    NOT NULL,
    UltimaVersion       int              NOT NULL,
    UltimaActualizacion datetime2        NOT NULL
);
```

```csharp
using System.Data;
using Dapper;

public class CuentaBancariaProyeccion(IDbConnectionFactory connectionFactory)
{
    public async Task ProjectAsync(StoredEvent stored, CancellationToken ct)
    {
        // La proyección escribe en la base de datos de lectura: usa la conexión de escritura
        using var connection = connectionFactory.GetWriteConnection();

        int filas = stored.Data switch
        {
            // Solo inserta si la cuenta aún no está en la vista
            CuentaCreadaEvent e => await connection.ExecuteAsync("""
                INSERT INTO Vista_CuentasBancarias (Id, Titular, SaldoActual, UltimaVersion, UltimaActualizacion)
                SELECT @Id, @Titular, 0, @Version, @OccurredOn
                WHERE NOT EXISTS (SELECT 1 FROM Vista_CuentasBancarias WHERE Id = @Id)
                """, new { Id = e.AggregateId, e.Titular, stored.Version, e.OccurredOn }),

            DineroDepositadoEvent e => await AplicarMovimientoAsync(connection, stored, e.Importe),
            DineroRetiradoEvent e   => await AplicarMovimientoAsync(connection, stored, -e.Importe),
            _ => 1   // eventos que esta proyección no necesita
        };

        if (filas == 0)
        {
            int? ultima = await connection.ExecuteScalarAsync<int?>(
                "SELECT UltimaVersion FROM Vista_CuentasBancarias WHERE Id = @Id",
                new { Id = stored.StreamId });

            // Ya aplicado (entrega duplicada): se ignora sin error
            if (ultima >= stored.Version) return;

            // Falta un evento anterior: se lanza para que el proceso lo reintente más tarde
            throw new InvalidOperationException(
                $"Hueco en {stored.StreamId}: vista en {ultima?.ToString() ?? "ninguna"}, llega {stored.Version}.");
        }
    }

    // Solo aplica el movimiento si la vista está justo en la versión anterior
    private static Task<int> AplicarMovimientoAsync(IDbConnection connection, StoredEvent stored, decimal delta) =>
        connection.ExecuteAsync("""
            UPDATE Vista_CuentasBancarias
            SET SaldoActual = SaldoActual + @Delta,
                UltimaVersion = @Version,
                UltimaActualizacion = @OccurredOn
            WHERE Id = @Id AND UltimaVersion = @Version - 1
            """, new { Id = stored.StreamId, Delta = delta, stored.Version, stored.Data.OccurredOn });
}
```

**Cómo se comporta:**

| Situación | Vista antes                    | Evento que llega             | Resultado                                                    |
| --------- | ------------------------------ | ---------------------------- | ------------------------------------------------------------ |
| Normal    | `UltimaVersion = 1`, saldo 0   | v2, depósito de 100          | Saldo 100, `UltimaVersion = 2`                               |
| Duplicado | `UltimaVersion = 2`, saldo 100 | v2 otra vez                  | 0 filas; `ultima` (2) >= 2: se ignora, el saldo sigue en 100 |
| Hueco     | `UltimaVersion = 2`            | v4 (la v3 aún no ha llegado) | 0 filas; `ultima` (2) < 4: excepción y reintento posterior   |

Esta clase actúa como puente: traduce los eventos inmutables del dominio en operaciones `INSERT` y `UPDATE` sobre una tabla diseñada para ser consultada rápidamente.

Reconstruir una vista es posible, pero no es trivial. Si `Vista_CuentasBancarias` se corrompe o cambian sus requisitos, se puede regenerar reproduciendo todos los eventos del almacén, lo que no sería posible en un sistema CRUD. Para hacerlo bien hace falta:

- **Proyecciones idempotentes** como la anterior, porque la reproducción puede interrumpirse y reanudarse.
- **Un punto de control (_checkpoint_):** la posición del último evento procesado, guardada por la proyección, para saber desde dónde continuar.
- Que todos los tipos de evento históricos, incluidas sus versiones antiguas, sigan pudiendo deserializarse (_upcasting_).
- **Tiempo y un plan de corte:** con muchos eventos, lo habitual es construir la vista nueva en otra tabla mientras la antigua sigue sirviendo consultas y cambiar de una a otra al terminar.

---

# Cuadernillos del Alumno (laboratorio)

En esta parte se aplica la teoría de la Parte I sobre el proyecto de ejemplo **B2BOrders**: comandos organizados por funcionalidad, un almacén de eventos híbrido y un modelo de lectura alimentado por proyecciones.

---

## Cuadernillo 10.1: CQRS y Vertical Slicing

**Bloque 10: CQRS y Event Sourcing** · Duración: 10-15 min · Nivel: Avanzado

**Objetivo:** implementar la parte de Escritura (Commands) de CQRS organizando el código por funcionalidades ("Vertical Slicing") y encapsulando la lógica en el Dominio.

### Conceptos Clave

1. **CQRS (Command Query Responsibility Segregation):** separamos las operaciones que leen datos (Queries -> Dapper) de las que modifican datos (Commands -> EF Core).
2. **Vertical Slicing:** en lugar de organizar el proyecto por capas técnicas (carpetas Commands, Handlers), lo organizamos por Features (`ShipOrder`, `DeliverOrder`). Cada carpeta contiene todo lo necesario para esa funcionalidad.
3. **Rich Domain Model:** los comandos (Handlers) no toman decisiones de negocio; solo orquestan. La entidad `Order` es quien decide si un cambio de estado es válido.
4. **Null Safety:** al trabajar con Value Objects nullables (`Money?`), debemos validar explícitamente que no sean `null` antes de acceder a sus propiedades para evitar excepciones en tiempo de ejecución.

### Laboratorio 1: Lógica de Dominio y Corrección de Errores

Actualizamos la entidad `Order` para soportar el ciclo de vida completo y corregimos el posible error de referencia nula.

**Archivo:** `B2BOrders.Domain/Orders/Order.cs`

```csharp
// 1. Corrección del error CS8602 (Null Reference)
public void MarkAsPaid(string PaymentId)
{
    if (Status == OrderStatus.Paid) return;

    // Validamos NULL explícitamente antes de acceder a .Amount
    if (TotalAmount is null || TotalAmount.Amount <= 0)
        throw new InvalidOperationException("No se puede pagar un pedido con importe cero, negativo o nulo.");

    Status = OrderStatus.Paid;
    AddDomainEvent(new OrderPaidDomainEvent(Id, PaymentId, TotalAmount));
}

// 2. Nuevos comportamientos para CQRS
public void Ship()
{
    if (Status != OrderStatus.Paid)
        throw new InvalidOperationException("Solo se pueden enviar pedidos pagados.");

    Status = OrderStatus.Shipped;
}

public void Deliver()
{
    if (Status != OrderStatus.Shipped)
        throw new InvalidOperationException("Solo se pueden entregar pedidos enviados.");

    Status = OrderStatus.Delivered;
}
```

### Laboratorio 2: Vertical Slicing (Application)

Creamos una carpeta por cada caso de uso. Esto mantiene el código ordenado y fácil de mantener.

#### Feature 1: ShipOrder

**Ubicación:** `B2BOrders.Application/Orders/ShipOrder/`

**Archivo:** `ShipOrderCommand.cs`

```csharp
using MediatR;

// Usamos 'int' porque la entidad usa int como ID
public record ShipOrderCommand(int OrderId) : IRequest<bool>;
```

**Archivo:** `ShipOrderHandler.cs`

```csharp
using B2BOrders.Domain.Orders;
using MediatR;

namespace B2BOrders.Application.Orders.ShipOrder;

public class ShipOrderHandler : IRequestHandler<ShipOrderCommand, bool>
{
    private readonly IOrderRepository _repository;

    public ShipOrderHandler(IOrderRepository repository) => _repository = repository;

    public async Task<bool> Handle(ShipOrderCommand request, CancellationToken ct)
    {
        var order = await _repository.GetByIdAsync(request.OrderId, ct);
        if (order == null) return false;

        try
        {
            order.Ship();                              // Lógica de Dominio
            await _repository.UpdateAsync(order, ct);  // Persistencia
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }
}
```

#### Feature 2: DeliverOrder

**Ubicación:** `B2BOrders.Application/Orders/DeliverOrder/`

**Archivo:** `DeliverOrderCommand.cs`

```csharp
using MediatR;

// IMPORTANTE: Corregido de Guid a int para evitar error CS1503
public record DeliverOrderCommand(int OrderId) : IRequest<bool>;
```

**Archivo:** `DeliverOrderHandler.cs`

```csharp
using B2BOrders.Domain.Orders;
using MediatR;

namespace B2BOrders.Application.Orders.DeliverOrder;

public class DeliverOrderHandler : IRequestHandler<DeliverOrderCommand, bool>
{
    private readonly IOrderRepository _repository;

    public DeliverOrderHandler(IOrderRepository repository) => _repository = repository;

    public async Task<bool> Handle(DeliverOrderCommand request, CancellationToken ct)
    {
        var order = await _repository.GetByIdAsync(request.OrderId, ct);
        if (order == null) return false;

        try
        {
            order.Deliver();
            await _repository.UpdateAsync(order, ct);
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }
}
```

### Laboratorio 3: Endpoints (API)

Exponemos los comandos. Recuerda importar los nuevos namespaces creados por las carpetas nuevas.

**Archivo:** `B2BOrders.Api/OrdersEndpoints.cs`

```csharp
using B2BOrders.Application.Orders.ShipOrder;
using B2BOrders.Application.Orders.DeliverOrder;

// ...

app.MapPost("/orders/{id}/ship", async (int id, IMediator mediator) =>
{
    var success = await mediator.Send(new ShipOrderCommand(id));
    return success ? Results.Ok() : Results.BadRequest("No se pudo enviar.");
});

app.MapPost("/orders/{id}/deliver", async (int id, IMediator mediator) =>
{
    var success = await mediator.Send(new DeliverOrderCommand(id));
    return success ? Results.Ok() : Results.BadRequest("No se pudo entregar.");
});
```

### Guía de Resolución de Problemas (Troubleshooting)

Errores corregidos durante la sesión:

| Error / Síntoma                                      | Causa                                                                                                 | Solución                                                                 |
| ---------------------------------------------------- | ----------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| `CS8602: Dereference of a possibly null reference`   | Acceder a `TotalAmount.Amount` cuando `TotalAmount` es nullable (`Money?`) sin verificar nulos antes. | Añadir validación `if (TotalAmount is null ...)`.                        |
| `CS1503: Cannot convert from 'System.Guid' to 'int'` | Definir el comando con `Guid OrderId` cuando el repositorio (`GetByIdAsync`) espera un `int`.         | Cambiar la propiedad del comando a `int OrderId`.                        |
| Handlers no encontrados                              | Al crear nuevas carpetas, a veces MediatR no los escanea si no se reconstruye el proyecto.            | Ejecutar `dotnet build` para asegurar que se registran los nuevos tipos. |

### Siguiente Paso: Vídeo 10.2

Ahora que tenemos comandos que modifican el estado (`Ship`, `Deliver`), perderemos el historial de cuándo ocurrió cada cambio si solo sobrescribimos el campo `Status`.

En el próximo vídeo introduciremos Event Sourcing (conceptualmente) y cómo guardar un historial de eventos para no perder datos.

---

## Cuadernillo 10.2: Event Store y Auditoría

**Bloque 10: CQRS y Event Sourcing** · Duración: 10-15 min · Nivel: Avanzado

**Objetivo:** implementar un sistema de Event Sourcing Híbrido que registre la historia inmutable del pedido, corrigiendo dependencias circulares mediante la Inversión de Control.

### Conceptos Clave

1. **Event Sourcing Híbrido:** en lugar de guardar solo eventos (que complica las consultas) o solo estado (que pierde la historia), guardamos ambos.
   - **Tabla `Orders`:** estado actual (para Dapper y Queries rápidas).
   - **Tabla `OrderEvents`:** historial inmutable de todo lo ocurrido (para Auditoría y Reconstrucción).
2. **Inversión de Dependencias (DIP):** las capas de alto nivel (Application) no deben depender de las de bajo nivel (Infrastructure).
   - **Mal:** Handler (App) depende de `EfCoreEventStore` (Infra).
   - **Bien:** Handler (App) depende de `IEventStore` (App), implementado por `EfCoreEventStore` (Infra).
3. **Transaccionalidad Implícita:** al usar el mismo `DbContext` para el repositorio y el EventStore, `SaveChangesAsync` (llamado en el repositorio) guarda el pedido y los eventos atómicamente. Todo o nada.

### Laboratorio 1: La Estructura de Datos (Infrastructure)

Primero definimos dónde vamos a guardar los eventos.

**Archivo:** `B2BOrders.Infrastructure/Orders/OrderEvent.cs`

```csharp
public class OrderEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int OrderId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string EventData { get; set; } = string.Empty; // JSON
    public DateTime OccurredOn { get; set; }
}
```

**Archivo:** `B2BOrders.Infrastructure/Orders/OrdersDbContext.cs`

Añadir el `DbSet` para que EF Core cree la tabla.

```csharp
public DbSet<OrderEvent> OrderEvents { get; set; }
```

### Laboratorio 2: El Servicio y la Arquitectura (DIP)

Aquí corregimos el error de dependencia circular. Definimos el contrato "en casa" (Application) y la implementación "fuera" (Infrastructure).

#### 1. El Contrato (Application)

**Ubicación:** `B2BOrders.Application/Common/Interfaces/IEventStore.cs`

```csharp
using B2BOrders.Domain.Orders;

namespace B2BOrders.Application.Common.Interfaces;

public interface IEventStore
{
    Task AppendAsync<T>(int orderId, T domainEvent) where T : IDomainEvent;
}
```

#### 2. La Implementación (Infrastructure)

**Ubicación:** `B2BOrders.Infrastructure/Services/EfCoreEventStore.cs`

```csharp
using System.Text.Json;
using B2BOrders.Application.Common.Interfaces; // Referencia correcta
using B2BOrders.Domain.Orders;
using B2BOrders.Infrastructure.Orders;

namespace B2BOrders.Infrastructure.Services;

public class EfCoreEventStore : IEventStore
{
    private readonly OrdersDbContext _context;

    public EfCoreEventStore(OrdersDbContext context) => _context = context;

    public async Task AppendAsync<T>(int orderId, T domainEvent) where T : IDomainEvent
    {
        var eventEntity = new OrderEvent
        {
            OrderId = orderId,
            EventType = domainEvent.GetType().Name,
            OccurredOn = domainEvent.OccurredOn,
            EventData = JsonSerializer.Serialize(domainEvent)
        };

        _context.OrderEvents.Add(eventEntity);
    }
}
```

Recuerda registrarlo en `Program.cs`: `builder.Services.AddScoped<IEventStore, EfCoreEventStore>();`

### Laboratorio 3: Emitir Eventos (Domain)

El dominio no sabe de bases de datos, solo "grita" lo que ha pasado.

**Archivo:** `B2BOrders.Domain/Orders/Order.cs`

```csharp
public void Ship()
{
    if (Status != OrderStatus.Paid)
        throw new InvalidOperationException("Solo se pueden enviar pedidos pagados.");

    Status = OrderStatus.Shipped;

    // El dominio registra el hecho
    AddDomainEvent(new OrderShippedDomainEvent(Id));
}
```

(Asegúrate de tener el `record OrderShippedDomainEvent` creado).

### Laboratorio 4: Orquestación en el Handler (Application)

El Handler une las piezas. Fíjate que solo depende de la interfaz `IEventStore`.

**Archivo:** `B2BOrders.Application/Orders/ShipOrder/ShipOrderHandler.cs`

```csharp
using B2BOrders.Application.Common.Interfaces; // Usamos la interfaz
// ... otros usings

public class ShipOrderHandler : IRequestHandler<ShipOrderCommand, bool>
{
    private readonly IOrderRepository _orderRepository;
    private readonly IEventStore _eventStore;

    public ShipOrderHandler(IOrderRepository repo, IEventStore store)
    {
        _orderRepository = repo;
        _eventStore = store;
    }

    public async Task<bool> Handle(ShipOrderCommand request, CancellationToken ct)
    {
        var order = await _orderRepository.GetByIdAsync(request.OrderId, ct);
        if (order == null) return false;

        try
        {
            // 1. Dominio (Cambio estado + Genera evento)
            order.Ship();

            // 2. Recoger eventos y pasarlos al Store
            foreach (var evt in order.PullDomainEvents())
            {
                await _eventStore.AppendAsync(order.Id, evt);
            }

            // 3. Guardar TODO (Atomicidad)
            await _orderRepository.UpdateAsync(order, ct);
            return true;
        }
        catch { return false; }
    }
}
```

### Guía de Resolución de Problemas (Troubleshooting)

Errores críticos resueltos en esta sesión:

| Error / Síntoma                                                | Causa                                                                                                                       | Solución                                                                                                                            |
| -------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| `CS0234` / `CS0246`: Namespace 'Infrastructure' does not exist | Intentar usar una clase de Infraestructura (`EfCoreEventStore`) o una interfaz definida allí dentro de la capa Application. | Inversión de Dependencias: mover la interfaz `IEventStore` a Application. Application define el contrato, Infrastructure lo cumple. |
| Circular Dependency                                            | Si Application referencia a Infrastructure e Infrastructure a Application, el proyecto no compila.                          | Eliminar la referencia de Application -> Infrastructure. Las flechas siempre van hacia el centro (Domain/Application).              |
| Events not saving                                              | Los eventos se añaden al contexto pero no aparecen en BD.                                                                   | Asegurarse de llamar a `SaveChangesAsync` (o `UpdateAsync` del repositorio) al final del Handler.                                   |

---

## Cuadernillo 10.3: Proyecciones CQRS y Read Models

**Bloque 10: CQRS y Event Sourcing** · Duración: 15-20 min · Nivel: Avanzado

**Objetivo:** construir el lado de Lectura (_Read Side_) de nuestra arquitectura. Crearemos una tabla optimizada que se actualiza automáticamente reaccionando a eventos, permitiendo consultas instantáneas sin recalcular la historia.

### Conceptos Clave

1. **Proyección:** es el proceso de convertir una secuencia de eventos (historia) en un estado actual (tabla plana).
   - **Eventos:** Created -> Paid -> Shipped.
   - **Proyección:** `Status: Shipped`, `LastUpdate: 18:30`.
2. **Read Model:** una tabla de base de datos diseñada específicamente para lo que la UI necesita mostrar. No tiene lógica de negocio, solo datos listos para leer.
3. **IDs Manuales vs Identity:** en un Read Model, la Clave Primaria (`OrderId`) suele ser una copia del ID del Agregado original. Por tanto, no debe ser autoincremental (Identity), ya que nosotros insertamos el valor específico.

### Laboratorio 1: El Modelo de Lectura (Read Model)

Definimos la estructura de la tabla de lectura.

**Archivo:** `B2BOrders.Application/Orders/ReadModels/OrderStatusHistory.cs`

```csharp
public class OrderStatusHistory
{
    // Este ID coincidirá manualmente con el ID del Pedido
    public int OrderId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime LastUpdatedAt { get; set; }
}
```

### Laboratorio 2: Configuración de EF Core (¡Crítico!)

Para evitar el error `Cannot insert explicit value for identity column`, debemos decir a EF Core que el ID no lo genera la base de datos.

**Archivo:** `B2BOrders.Infrastructure/Orders/OrdersDbContext.cs`

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);

    // ... otras configuraciones ...

    // CONFIGURACIÓN VITAL PARA PROYECCIONES
    modelBuilder.Entity<OrderStatusHistory>(b =>
    {
        b.HasKey(x => x.OrderId);

        // Importante: Desactiva el auto-incremental
        b.Property(x => x.OrderId).ValueGeneratedNever();
    });
}
```

Recuerda añadir el `DbSet<OrderStatusHistory> OrderStatusHistories { get; set; }`.

### Laboratorio 3: El Repositorio de Lectura

Implementamos la lógica de "Upsert" (Insertar o Actualizar).

**Interfaz (Application):** `IOrderStatusRepository.cs`

```csharp
public interface IOrderStatusRepository
{
    Task UpdateStatusAsync(int orderId, string status, DateTime occurredOn);
    Task<OrderStatusHistory?> GetAsync(int orderId);
}
```

**Implementación (Infrastructure):** `EfOrderStatusRepository.cs`

```csharp
public async Task UpdateStatusAsync(int orderId, string status, DateTime occurredOn)
{
    var history = await _context.OrderStatusHistories.FindAsync(orderId);

    if (history == null)
    {
        // Al no ser Identity, asignamos el ID manualmente aquí
        history = new OrderStatusHistory { OrderId = orderId };
        _context.OrderStatusHistories.Add(history);
    }

    history.Status = status;
    history.LastUpdatedAt = occurredOn;

    await _context.SaveChangesAsync();
}
```

### Laboratorio 4: El Proyector (Logic)

El componente que escucha eventos y llama al repositorio. Debe manejar todos los cambios de estado.

**Archivo:** `B2BOrders.Application/Orders/Projectors/OrderStatusProjector.cs`

```csharp
public class OrderStatusProjector :
    INotificationHandler<OrderCreatedDomainEvent>,
    INotificationHandler<OrderPaidDomainEvent>,
    INotificationHandler<OrderShippedDomainEvent>,
    INotificationHandler<OrderDeliverDomainEvent>
{
    private readonly IOrderStatusRepository _repository;

    public OrderStatusProjector(IOrderStatusRepository repository)
    {
        _repository = repository;
    }

    // Ejemplo para Create
    public async Task Handle(OrderCreatedDomainEvent n, CancellationToken ct)
        => await _repository.UpdateStatusAsync(n.OrderId, "New", n.OccurredOn);

    // Ejemplo para Pay (Asegúrate de tener el evento creado)
    public async Task Handle(OrderPaidDomainEvent n, CancellationToken ct)
        => await _repository.UpdateStatusAsync(n.OrderId, "Paid", n.OccurredOn);

    // ... Implementar Ship y Deliver igual ...
}
```

### Laboratorio 5: API y Validaciones

Exponemos los datos y aseguramos que la creación de pedidos sea robusta (aprendido tras el error de importe 0).

**Endpoint (Lectura):**

```csharp
app.MapGet("/orders/{id}/status", async (int id, IOrderStatusRepository repo) =>
{
    var history = await repo.GetAsync(id);
    return history is null ? Results.NotFound() : Results.Ok(history);
});
```

**Validación DTO (Escritura - `CreateOrderHandler`):** asegurar coincidencia entre JSON (`unitPrice`) y DTO C# (`UnitPrice`) para evitar importes a 0.

```csharp
// Validación defensiva en el Handler
if (item.UnitPrice <= 0)
    throw new ArgumentException("El precio no puede ser 0.");
```

### Guía de Resolución de Problemas (Troubleshooting)

Errores reales encontrados y solucionados en esta sesión:

| Error / Síntoma           | Causa                                                                                               | Solución                                                                                                       |
| ------------------------- | --------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| Identity Insert Error     | Intentar guardar un ID manual (ej: 1012) en una columna configurada como Autoincremental en SQL.    | Usar `.ValueGeneratedNever()` en `OnModelCreating` y recrear la tabla/migración.                               |
| Migration Conflict        | `"There is already an object named..."` al aplicar migraciones tras borrar tablas manualmente.      | _Nuclear Option:_ `dotnet ef database drop` + `dotnet ef database update`. Reiniciar el estado de migraciones. |
| `TotalAmount = 0`         | El JSON enviado (`price`) no coincidía con el DTO (`UnitPrice`), dejando el valor en 0 por defecto. | Alinear nombres (PascalCase/camelCase) y añadir validaciones `if (price <= 0) throw...` en el Handler.         |
| 500 Internal Server Error | Excepción no capturada en `PayOrderHandler` cuando el servicio de facturación rechaza el pago.      | Envolver la llamada externa en `try/catch` y devolver `false` o `BadRequest` en lugar de explotar.             |
