# Endurecer la imagen y las sondas del servicio de Catálogo: resolución

## Tarea 1. Dockerfile

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Catalogo.Api/Catalogo.Api.csproj", "Catalogo.Api/"]
RUN dotnet restore "Catalogo.Api/Catalogo.Api.csproj"
COPY . .
RUN dotnet publish "Catalogo.Api/Catalogo.Api.csproj" -c Release -o /app/publish \
    /p:UseAppHost=false --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
USER 1654
ENTRYPOINT ["dotnet", "Catalogo.Api.dll"]
```

- **Imagen final:** la imagen `aspnet` chiseled solo trae el runtime (sin SDK, sin shell, sin gestor de paquetes). Se usa la variante `-extra` porque la imagen chiseled básica no incluye ICU y los precios con la cultura es-ES no se formatearían bien.
- **Caché de capas:** primero se copia solo el `.csproj` y se hace `restore`, de modo que esa capa se reutiliza mientras no cambien las dependencias. Si `Catalogo.Api` referencia otros proyectos, hay que copiar también sus `.csproj` antes del `restore`.
- **Puerto:** Kestrel escucha en 8080 (`ASPNETCORE_HTTP_PORTS` y `EXPOSE 8080`, en lugar del 80 que no coincidía).
- **Usuario:** `USER 1654` es el usuario `app` de las imágenes de .NET. Se indica en formato numérico porque con `runAsNonRoot: true` el kubelet no puede verificar un usuario dado por nombre.

## Tarea 2. `Program.cs`

```csharp
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks()
    .AddSqlServer(builder.Configuration.GetConnectionString("CatalogoDb")!,
        name: "sqlserver", tags: ["ready"])
    .AddRedis(builder.Configuration.GetConnectionString("Cache")!,
        name: "redis", tags: ["ready"]);

var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions {
    Predicate = check => check.Tags.Contains("ready")
});

app.Run();
```

**Paquetes NuGet necesarios:**

- `AspNetCore.HealthChecks.SqlServer`
- `AspNetCore.HealthChecks.Redis`

El middleware base de health checks ya viene en el framework de ASP.NET Core y no necesita paquete adicional.

## Tarea 3. Sondas en `deployment.yaml`

```yaml
startupProbe:
  httpGet: { path: /health/live, port: 8080 }
  periodSeconds: 10
  failureThreshold: 9
livenessProbe:
  httpGet: { path: /health/live, port: 8080 }
  periodSeconds: 10
  failureThreshold: 3
readinessProbe:
  httpGet: { path: /health/ready, port: 8080 }
  periodSeconds: 10
  failureThreshold: 2
```

La sonda de arranque usa `/health/live` para que una caída de SQL Server o Redis durante el arranque no provoque reinicios. Mientras no tenga éxito, Kubernetes no ejecuta las sondas de liveness ni de readiness.

## Tarea 4. Predicciones

- **(a) Redis deja de responder 5 minutos:** a lo sumo a los ~20 s (2 fallos de readiness × 10 s) el Pod pasa a NotReady y sale de los endpoints del Service, sin reiniciarse porque liveness no depende de Redis; vuelve a Ready con la primera sonda correcta (≤10 s) tras recuperarse Redis.
- **(b) La aplicación queda bloqueada:** a lo sumo a los ~30 s (3 fallos de liveness × 10 s) el kubelet mata el contenedor y lo reinicia (antes, a los ~20 s, readiness ya lo habrá sacado del Service).
- **(c) Un arranque tarda 90 s:** el contenedor se reinicia a los ~80 s, cuando se agotan los 9 fallos de la startup probe, y como el siguiente arranque vuelve a tardar 90 s entra en bucle de reinicios (CrashLoopBackOff).
