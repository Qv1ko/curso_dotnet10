# Decisiones de arquitectura en "TallerYa": resolución

## Tarea 1. Estilo de arquitectura por módulo

| Elemento                 | Decisión                | Justificación                                                                                                                                                                                   |
| ------------------------ | ----------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Usuarios internos        | CRUD tradicional        | Solo 5 escrituras y 20 lecturas al día con reglas de "campos obligatorios": no compensa la complejidad de separar modelos.                                                                      |
| Reservas                 | CQRS sin Event Sourcing | Hay 1.200.000 lecturas frente a 8.000 escrituras (150:1) y reglas complejas, lo que justifica separar y escalar la lectura, pero no se exige histórico, así que basta guardar el estado actual. |
| Liquidaciones a talleres | CQRS con Event Sourcing | Exigen histórico obligatorio y auditoría legal de 5 años sobre cada movimiento, y un log inmutable de eventos lo da de forma natural.                                                           |

## Tarea 2. Clasificación de mensajes

| Elemento                | Clasificación                                 | Problema y corrección                                                                                                                                                                                                                                                                                      |
| ----------------------- | --------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `CrearReservaCommand`   | Comando                                       | **Mal comportamiento:** un comando no debe devolver la reserva completa con datos del cliente. Debe devolver solo el `ReservaId` (o el resultado de éxito/error), y los datos se leen con una consulta aparte (`ObtenerReservaQuery`).                                                                     |
| `ReservaCancelada`      | Evento                                        | **Bien formado** (pasado, inmutable, con `ReservaId`, `FechaCancelacion` y `Motivo`). **Mal ubicado:** Reservas es CQRS sin Event Sourcing, así que no se guarda en el Event Store; se persiste el estado en la base de escritura y el evento se publica en el bus para actualizar la lectura y notificar. |
| `ActualizarSaldoTaller` | Evento mal nombrado (el nombre es de comando) | **Mal nombre:** el imperativo describe una orden, no un hecho. Debe llamarse `AbonoRegistrado` (con `LiquidacionId`, `Importe`, fecha), en pasado y coherente con D3. El saldo no se guarda: se deriva de los eventos o de la proyección.                                                                  |
| `ObtenerFacturaQuery`   | Consulta                                      | **Mal comportamiento:** una consulta no debe tener efectos secundarios. Debe limitarse a devolver la factura, y el marcado como descargada pasa a un comando aparte (`MarcarFacturaDescargada`) que emite el evento `FacturaDescargada`.                                                                   |

## Tarea 3. Consultas sobre el Event Store

| Elemento                                                             | Decisión                          | Justificación                                                                                                                                                         |
| -------------------------------------------------------------------- | --------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| C1: movimientos de la liquidación L-2451                             | Se resuelve contra el Event Store | Es leer el stream completo de un único agregado por su identificador, que es justo para lo que está pensado.                                                          |
| C2: pendientes de abono de los últimos 7 días, ordenadas por importe | Exige proyección                  | Requiere filtrar por estado y fecha y ordenar por importe a través de muchos streams, y el Event Store no ofrece ese tipo de consulta.                                |
| C3: total de reclamaciones del mes pasado en toda la plataforma      | Exige proyección                  | Es una agregación transversal a todos los streams por tipo de evento y fecha, que debe estar precalculada en un modelo de lectura (por ejemplo, un contador mensual). |

## Tarea 4. Afirmaciones del borrador

### D1: **Incorrecta**

**Valoración:** actualizar la proyección en la misma transacción que el Event Store acopla escritura y lectura: ambas deben compartir transacción y almacenamiento, lo que impide escalar la lectura de forma independiente y anula el sentido de CQRS. La proyección debe actualizarse de forma asíncrona, con consistencia eventual.

**Texto corregido:** "La proyección de liquidaciones se actualizará de forma asíncrona, suscribiéndose a los eventos del Event Store una vez confirmada la escritura. Aceptamos consistencia eventual y así escalaremos la lectura de forma independiente."

### D2: **Correcta**

**Valoración:** los eventos son inmutables, por lo que un error no se edita ni se borra, sino que se corrige con un evento de compensación. Esto conserva el rastro completo que exige la auditoría de 5 años. Matiz recomendable: que el evento de compensación referencie el movimiento que corrige.

### D3: **Incorrecta**

**Valoración:** que el bus entregue "al menos una vez" significa que puede haber duplicados. La sentencia `Pendiente = Pendiente - @Importe` no es idempotente, así que un `AbonoRegistrado` duplicado restaría dos veces y el pendiente sería inexacto. Además, no se garantiza por sí sola el orden de aplicación.

**Texto corregido:** "El bus entrega cada evento al menos una vez, por lo que puede haber duplicados. Para que el pendiente de la vista sea exacto, la proyección debe ser idempotente: registrará el identificador de cada evento procesado y aplicará el abono y ese registro en la misma transacción, ignorando los eventos ya aplicados."

```sql
BEGIN TRAN;

-- EventoId con restricción UNIQUE: si ya existe, falla y se descarta el duplicado
INSERT INTO Eventos_Procesados (EventoId) VALUES (@EventoId);

UPDATE Vista_Liquidaciones
SET Pendiente = Pendiente - @Importe
WHERE Id = @Id;

COMMIT;
```
