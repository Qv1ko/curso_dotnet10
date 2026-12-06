# Revisión del diseño de la plataforma logística RutaViva: resolución

## Tarea 1. Tecnología de persistencia

| Elemento                      | Tecnología                            | Justificación                                                                                                                                                                 |
| ----------------------------- | ------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| E1. Expediciones (escrituras) | EF Core 10 sobre SQL Server           | Guarda la expedición con sus bultos e importes en una única transacción atómica, y su modelo de dominio rico encaja con el seguimiento de cambios y los agregados de EF Core. |
| E2. Expediciones (panel)      | Dapper sobre la misma base SQL Server | Solo lectura, alto volumen y DTO planos: Dapper ejecuta SQL de listados paginados y los mapea directamente, sin el coste del seguimiento de cambios.                          |
| E3. Catálogo de mercancías    | MongoDB                               | Cada mercancía tiene atributos distintos (temperatura, peligrosidad), lo que encaja con documentos de esquema flexible que se leen enteros y con muchas lecturas.             |

## Tarea 2. Decisiones del borrador

| Decisión                                                                               | Valoración | Corrección                                                                                                                                                                                                                                    |
| -------------------------------------------------------------------------------------- | ---------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| D1. Facturación lee la tabla `Expediciones` de otra base                               | Incorrecta | Hay que respetar el principio de una base de datos por microservicio: Facturación debe obtener los datos mediante la API de Expediciones o consumiendo eventos de integración y manteniendo su propia copia local.                            |
| D2. Guardar, publicar tras confirmar y solo registrar el error si el broker está caído | Incorrecta | Es una escritura doble que pierde eventos: hay que aplicar el patrón Transactional Outbox, guardando el evento en una tabla outbox en la misma transacción que la expedición y publicándolo desde un proceso en segundo plano con reintentos. |
| D3. Solo el API Gateway valida el JWT                                                  | Incorrecta | Hay que aplicar defensa en profundidad (zero trust): cada microservicio debe validar el JWT con el middleware JwtBearer y aplicar sus propias políticas de autorización.                                                                      |
| D4. Cada microservicio genera su identificador de correlación en `X-RutaViva-Id`       | Incorrecta | La correlación solo funciona si el identificador nace en la entrada y se propaga: hay que usar el estándar W3C Trace Context (cabecera `traceparent`) con OpenTelemetry, de modo que todos los servicios compartan el mismo `TraceId`.        |
| D5. Un único workflow compila y despliega todos los microservicios en cada commit      | Incorrecta | Rompe el despliegue independiente: debe haber un pipeline por microservicio (con workflows reutilizables) activado con filtros `paths`, de modo que solo se compile y despliegue el servicio que ha cambiado.                                 |
| D6. Proyecto de contratos compartido, con tipos simples y versión en el nombre         | Correcta   | Un proyecto que contiene solo contratos (sin lógica), con tipos simples y nombres versionados como `ExpedicionConfirmadaV1`, permite evolucionar los eventos sin romper a los consumidores.                                                   |

## Tarea 3. Coordinación del flujo

- **Coordinación:** coreografía, porque no hay pasos condicionales ni compensaciones y bastan dos reacciones independientes (Almacén y Notificaciones) al mismo hecho, sin necesidad de un orquestador central.
- **Qué recibe Almacén:** un evento de integración (por ejemplo `ExpedicionConfirmadaV1`), ya que cruza los límites del servicio. Un evento de dominio solo circula dentro del propio servicio de Expediciones.
- **Por dónde viaja:** por el broker de mensajería (RabbitMQ), publicado de forma fiable mediante el Outbox de la tarea 2.

## Tarea 4. Estrategia de despliegue de Expediciones

**Blue/Green.** Se despliega la nueva versión (green) en paralelo a la actual (blue), duplicando temporalmente la infraestructura, y tras validarla se cambia el selector del `Service` (o el enrutado del Ingress) hacia green. Revertir una versión defectuosa consiste en devolver el selector a blue, lo que ocurre en segundos, y como no se necesita exposición gradual no hace falta Canary.
