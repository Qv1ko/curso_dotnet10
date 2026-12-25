# Tema 14: Despliegue y Orquestación
## Imágenes .NET 10, Docker Compose y Kubernetes

**Nivel:** Intermedio-Avanzado / Avanzado

**Objetivo:** dejar de depender de «en mi máquina funciona». Empaquetar la API en un contenedor optimizado, levantar la infraestructura (SQL Server, RabbitMQ y API) con un solo comando, describirla en manifiestos de Kubernetes, exponerla y documentar el despliegue.

## Índice

1. [Construcción de imágenes seguras y eficientes](#1-construcción-de-imágenes-seguras-y-eficientes)
2. [Orquestación local con Docker Compose](#2-orquestación-local-con-docker-compose)
3. [Sondas en Kubernetes](#3-sondas-en-kubernetes)
4. [Manifiestos de Kubernetes](#4-manifiestos-de-kubernetes)
5. [Exposición con Ingress](#5-exposición-con-ingress)
6. [Patrones de despliegue avanzado](#6-patrones-de-despliegue-avanzado)
7. [Despliegue en Azure](#7-despliegue-en-azure)
8. [Documentación del despliegue](#8-documentación-del-despliegue)
9. [Resolución de problemas](#9-resolución-de-problemas)

---

## 1. Construcción de imágenes seguras y eficientes

### 1.1. Fundamentos

No basta con que una aplicación se ejecute dentro de un contenedor: la imagen debe ser pequeña, segura y de arranque rápido. Una imagen mal construida:

- Consume ancho de banda innecesario en el registro (como Azure Container Registry).
- Aumenta la superficie de ataque.
- Ralentiza el escalado horizontal, porque cada nodo nuevo debe descargarla antes de arrancar.

La imagen de producción debe incluir estrictamente lo necesario: sin código fuente, SDK, herramientas de depuración ni dependencias del sistema que el runtime no requiera. El diseño de la imagen depende del Dockerfile y de las decisiones de compilación; su automatización se ve en el tema de CI/CD.

### 1.2. Construcción multietapa y caché de capas

El *multi-stage build* usa varias imágenes base en un mismo `Dockerfile`:

- **Etapa de compilación:** imagen pesada con el SDK (~800 MB). Restaura, compila, prueba y publica.
- **Etapa de ejecución:** imagen ligera (~100 MB) solo con el runtime de ASP.NET Core, a la que se copian los binarios publicados.

Para aprovechar la caché de capas:

1. Copiar primero solo los `.csproj` o `.sln`.
2. Copiar también `Directory.Build.props`, `Directory.Packages.props` y `NuGet.config` si existen, porque influyen en la restauración.
3. Ejecutar `dotnet restore`.
4. Copiar el resto del código y ejecutar `dotnet publish`.

Si se copia todo al principio, cualquier cambio en un fichero invalida la caché de restauración de paquetes.

#### El fichero `.dockerignore`

`COPY . .` copia todo el contexto de construcción. Sin un `.dockerignore` en la raíz se enviarían las carpetas `bin/` y `obj/` locales (que pueden sobrescribir la restauración hecha en el contenedor), el historial de Git o secretos de desarrollo.

```text
**/bin/
**/obj/
**/.vs/
**/.vscode/
**/*.user
.git/
**/appsettings.Development.json
**/secrets.json
Dockerfile*
.dockerignore
```

### 1.3. Seguridad: imágenes Chiseled y usuarios non-root

#### Imágenes Chiseled / Distroless

Las distribuciones completas (Debian, Ubuntu) incluyen gestores de paquetes, shells y utilidades como `curl` o `wget`, que un atacante puede usar para descargar malware, escalar privilegios o moverse por el clúster. Las imágenes *chiseled* solo contienen lo necesario para el runtime: sin shell, gestor de paquetes ni utilidades de consola.

- Las variantes `-chiseled` activan la globalización invariante (`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true`) porque no incluyen ICU ni zonas horarias. Si se necesitan formatos por cultura o conversiones de zona horaria, usar `-chiseled-extra`.
- Al no tener shell, en la etapa final no se puede usar `RUN` ni un `HEALTHCHECK` basado en `curl`: la salud se comprueba con las sondas HTTP de Kubernetes.
- En .NET 10, las etiquetas por defecto (`aspnet:10.0`, `sdk:10.0`) se basan en Ubuntu 24.04 (Noble) y ya no se publican imágenes Debian. Las variantes se eligen por sufijo: `10.0-noble-chiseled`, `10.0-noble-chiseled-extra`, `10.0-alpine`, `10.0-azurelinux3.0`, etc.

#### Usuarios non-root

Desde .NET 8, las imágenes de Microsoft incluyen el usuario sin privilegios `app` (UID 1654), publicado en la variable `APP_UID`:

- Las imágenes chiseled ya se ejecutan con ese usuario.
- Las imágenes completas (`aspnet:10.0`, `aspnet:10.0-alpine`) se ejecutan como `root` salvo que se indique `USER $APP_UID`.

Se usa el UID numérico y no el nombre porque, con `runAsNonRoot: true`, Kubernetes solo puede verificar un UID. Con `USER app` el contenedor no arranca y aparece el error `image has non-numeric user (app), cannot verify user is non-root`.

Como ese usuario no puede abrir puertos inferiores a 1024, las imágenes de .NET escuchan por defecto en el **8080** (`ASPNETCORE_HTTP_PORTS=8080`).

### 1.4. Trimming y Native AOT

**Trimming:** analiza la aplicación al publicar y elimina ensamblados, tipos y métodos no usados.

- Requiere publicación autocontenida: `PublishTrimmed=true` exige un identificador de runtime (`-r linux-x64`).
- La imagen final puede ser `runtime-deps` en lugar de `aspnet`.
- El código con reflexión dinámica puede romperse; revisar los avisos (`IL2026`, `IL2104`...).

**Native AOT:** compila a código máquina para un sistema y arquitectura concretos (`linux-x64`, `linux-arm64`).

- No necesita el runtime de .NET, arranca antes y suele consumir menos memoria (útil en escalado agresivo o serverless).
- No admite generación dinámica de código, limita la reflexión y solo cubre parte de ASP.NET Core (API mínimas y gRPC, no MVC ni Blazor Server).
- Se activa con `<PublishAot>true</PublishAot>` (la plantilla `dotnet new webapiaot` ya lo incluye).
- Necesita clang y zlib, incluidos en la imagen `sdk:10.0-noble-aot`.
- La arquitectura de compilación debe coincidir con el identificador de runtime: un binario `linux-x64` no se ejecuta en un nodo ARM64.

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble-aot AS build
WORKDIR /src
COPY ["MiApiAot/MiApiAot.csproj", "MiApiAot/"]
RUN dotnet restore "MiApiAot/MiApiAot.csproj" -r linux-x64
COPY . .
RUN dotnet publish "MiApiAot/MiApiAot.csproj" -c Release -r linux-x64 --no-restore -o /app/publish

# runtime-deps: sin runtime de .NET, solo dependencias nativas; ya es non-root
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["./MiApiAot"]
```

### 1.5. Dockerfile de producción para una API .NET 10

```dockerfile
# ETAPA 1: Construcción
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Primero solo el proyecto, para cachear las dependencias NuGet
COPY ["MiApiDistribuida/MiApiDistribuida.csproj", "MiApiDistribuida/"]
RUN dotnet restore "MiApiDistribuida/MiApiDistribuida.csproj"
# Después el resto del código (.dockerignore excluye bin/, obj/, etc.)
COPY . .
WORKDIR "/src/MiApiDistribuida"
# UseAppHost=false: no genera el ejecutable nativo; se arranca con "dotnet"
RUN dotnet publish "MiApiDistribuida.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

# ETAPA 2: Producción (Chiseled, sin shell)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
# Ya es el usuario por defecto; declararlo protege ante un cambio de imagen base
USER $APP_UID
ENTRYPOINT ["dotnet", "MiApiDistribuida.dll"]
```

```bash
docker build -t mi-api:1.0.0 .
docker run --rm -p 8080:8080 mi-api:1.0.0
```

### 1.6. Publicación sin Dockerfile: `PublishContainer`

```bash
dotnet publish MiApiDistribuida/MiApiDistribuida.csproj -c Release \
  --os linux --arch x64 /t:PublishContainer \
  -p:ContainerRepository=mi-api \
  -p:ContainerImageTags=1.0.0 \
  -p:ContainerFamily=noble-chiseled
```

Las propiedades también pueden fijarse en el `.csproj`:

```xml
<PropertyGroup>
  <ContainerRepository>mi-api</ContainerRepository>
  <ContainerImageTags>1.0.0</ContainerImageTags>
  <ContainerFamily>noble-chiseled</ContainerFamily>
  <!-- Opcional: registro remoto al que se sube la imagen -->
  <ContainerRegistry>miregistro.azurecr.io</ContainerRegistry>
</PropertyGroup>
```

- Usa `aspnet:10.0` con la familia indicada, el usuario UID 1654, el puerto 8080 y arranca con `dotnet <proyecto>.dll`. `ContainerBaseImage` permite indicar otra imagen base.
- Sin `<InvariantGlobalization>true</InvariantGlobalization>`, al pedir `noble-chiseled` el SDK elige `noble-chiseled-extra`.
- Sin `ContainerRegistry`, la imagen se carga en el motor local (Docker o Podman). Con `ContainerArchiveOutputPath` se guarda como `.tar` sin necesitar motor (útil en CI).

El Dockerfile sigue siendo preferible para controlar las etapas, instalar herramientas de compilación (como en Native AOT) o compartir la receta con equipos que no usan .NET.

---

## 2. Orquestación local con Docker Compose

### 2.1. Conceptos clave

**Red y DNS.** En Docker, `localhost` significa «el propio contenedor». Si la API intenta conectar a `localhost:1433`, fallará. Docker Compose crea una red virtual donde los contenedores se llaman por su nombre de servicio (por ejemplo, `Server=sqlserver`).

**Inicialización de la base de datos.** Un SQL Server nuevo está vacío y la aplicación fallará si intenta leer datos. Se necesita un mecanismo de inicialización, como `EnsureCreatedAsync` en el endpoint de *seed*.

### 2.2. Laboratorio 1: Dockerfile de B2BOrders

Archivo `Dockerfile` en la raíz de la solución:

```dockerfile
# ETAPA 1: Construcción (SDK)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["B2BOrders.Api/B2BOrders.Api.csproj", "B2BOrders.Api/"]
# ... copias de otros proyectos (Application, Domain, Infra) ...
RUN dotnet restore "B2BOrders.Api/B2BOrders.Api.csproj"
COPY . .
WORKDIR "/src/B2BOrders.Api"
RUN dotnet publish -c Release -o /app/publish

# ETAPA 2: Ejecución (Runtime)
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
# Healthcheck nativo de Docker
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD curl --fail http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "B2BOrders.Api.dll"]
```

> **Nota de revisión:** las imágenes oficiales `aspnet:10.0` no incluyen `curl`, por lo que este `HEALTHCHECK` marcará el contenedor como *unhealthy* salvo que se instale. Además, este Dockerfile se ejecuta como `root`; añade `USER $APP_UID` (ver 1.3).

### 2.3. Laboratorio 2: `docker-compose.yml`

```yaml
services:
  # 1. SQL Server
  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    container_name: b2borders-sql
    environment:
      - MSSQL_SA_PASSWORD=Password_1234!
      - ACCEPT_EULA=Y
    networks:
      - b2b-network

  # 2. RabbitMQ (imagen con plugins de MassTransit)
  rabbitmq:
    image: masstransit/rabbitmq:latest
    container_name: b2borders-rabbit
    ports:
      - "15672:15672" # Panel web
    networks:
      - b2b-network

  # 3. API
  api:
    build: .
    container_name: b2borders-api
    ports:
      - "8080:8080"
    environment:
      # Sobrescribimos la configuración usando DNS internas
      - ConnectionStrings__DefaultConnection=Server=sqlserver;Database=B2BOrders_Docker;User Id=sa;Password=Password_1234!;TrustServerCertificate=True;
      - EventBus__Host=rabbitmq
    depends_on:
      - sqlserver
      - rabbitmq
    networks:
      - b2b-network

networks:
  b2b-network:
    driver: bridge
```

### 2.4. Laboratorio 3: Inicialización de datos (seed)

Para evitar el error `Cannot open database "B2BOrders_Docker"`, la base de datos se crea bajo demanda.

Archivo `B2BOrders.Api/OrdersEndpoints.cs`:

```csharp
app.MapPost("/seed", async (OrdersDbContext db) =>
{
    // Vital para entornos contenerizados nuevos:
    await db.Database.EnsureCreatedAsync();
    if (db.Orders.Count() > 100) return Results.Ok("Datos existentes.");
    // ... lógica de creación de datos ...
});
```

### 2.5. Puesta en marcha y verificación

1. Limpiar contenedores anteriores: `docker-compose down`.
2. Construir y levantar: `docker-compose up --build -d`.
3. Comprobar `GET http://localhost:8080/health/ready`. Si da 503, esperar 30 segundos a que SQL Server arranque; finalmente debe dar 200.
4. Inicializar con `POST http://localhost:8080/seed` (con token).
5. Probar `GET http://localhost:8080/orders/summary`.

---

## 3. Sondas en Kubernetes

### 3.1. Por qué son necesarias

La resiliencia consiste en asumir que las aplicaciones fallarán y recuperarse automáticamente. Que el proceso principal (PID 1) esté en ejecución no basta: puede estar en *deadlock*, haber perdido la base de datos o estar sobrecargado. El **Kubelet** de cada nodo ejecuta comprobaciones periódicas (sondas) y, según el resultado, reinicia el contenedor o lo aísla del tráfico. Son la base de los despliegues sin tiempo de inactividad.

### 3.2. Liveness: ¿sigue viva?

Detecta bloqueos o estados de los que la aplicación no puede recuperarse. Si falla superando el umbral, Kubernetes **reinicia el contenedor**.

No debe comprobar dependencias externas: si la base de datos cae, fallarían todas las réplicas a la vez, se reiniciarían sin resolver nada, el servicio se quedaría sin instancias y todas intentarían reconectarse a la vez. Debe ser ligera.

### 3.3. Readiness: ¿puede atender tráfico?

Si falla, Kubernetes **no reinicia**: retira la IP del Pod de los *Endpoints* del Service hasta que vuelva a tener éxito. Es el lugar para comprobar dependencias críticas (base de datos, caché, bus de mensajes).

### 3.4. Startup: ¿ha terminado de arrancar?

Protege los arranques lentos (Event Sourcing, precarga de cachés) y evita bucles de reinicio (`CrashLoopBackOff`). Hasta que tiene éxito por primera vez no se ejecutan las otras dos; después deja de ejecutarse. Si agota los intentos, el contenedor se reinicia.

```text
margen de arranque = initialDelaySeconds + failureThreshold × periodSeconds
```

Con `periodSeconds: 10` y `failureThreshold: 30` hay hasta 300 s para arrancar, mientras la liveness sigue detectando bloqueos en 30 s (3 × 10). El margen debe superar el peor arranque medido.

### 3.5. Resumen

| Sonda | Pregunta | Si falla | Qué comprueba |
| :--- | :--- | :--- | :--- |
| Startup | ¿Ha terminado de arrancar? | Reinicia al agotar los intentos | Lo mismo que liveness |
| Liveness | ¿Sigue viva? | Reinicia el contenedor | Solo el propio proceso |
| Readiness | ¿Puede atender tráfico? | Lo retira del Service, sin reiniciar | Dependencias críticas |

### 3.6. Health Checks en .NET 10

El middleware (`AddHealthChecks`, `MapHealthChecks`) forma parte de ASP.NET Core. Las comprobaciones de dependencias vienen en paquetes, como los de Xabaril: `AspNetCore.HealthChecks.SqlServer`, `AspNetCore.HealthChecks.Redis` o `AspNetCore.HealthChecks.Rabbitmq`.

- **Liveness:** un endpoint que responde 200 demuestra que Kestrel atiende peticiones.
- **Readiness:** comprobaciones de dependencias etiquetadas con `ready`.

La propiedad `Predicate` de `HealthCheckOptions` decide qué se ejecuta en cada ruta. Si todo está sano responde 200; si algo falla, 503.

`Program.cs` (paquetes: `AspNetCore.HealthChecks.SqlServer` y `AspNetCore.HealthChecks.Redis`):

```csharp
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// Comprobaciones de dependencias, etiquetadas como "ready"
builder.Services.AddHealthChecks()
    .AddSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")!,
        name: "BaseDeDatosSQL",
        tags: ["ready"])
    .AddRedis(
        builder.Configuration.GetConnectionString("Cache")!,
        name: "redis",
        tags: ["ready"]);

var app = builder.Build();

// Liveness y startup: no ejecuta ninguna comprobación
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

// Readiness: solo las comprobaciones "ready"
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.Run();
```

---

## 4. Manifiestos de Kubernetes

Los manifiestos son archivos YAML **declarativos** que describen el estado deseado: escalado, salud y configuración.

> **Nota de revisión:** el cuadernillo 14.2 presenta Docker Compose como «imperativo», pero sus archivos YAML también son declarativos. La diferencia principal es que Kubernetes orquesta un clúster y mantiene continuamente el estado deseado.

### 4.1. Objetos principales

- **ConfigMap:** separa la configuración del código.
- **Deployment:** crea, vigila y recrea las réplicas.
- **Service (ClusterIP):** IP interna estable y balanceo entre réplicas. Los demás Pods llaman al Service, no a los Pods.
- **Probes:** conectan el clúster con los Health Checks de la aplicación.

### 4.2. Ejemplo completo con las tres sondas

`deployment.yaml`:

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: mi-api-distribuida
spec:
  replicas: 3
  selector:
    matchLabels:
      app: mi-api
  template:
    metadata:
      labels:
        app: mi-api
    spec:
      securityContext:
        runAsNonRoot: true # exige un UID numérico distinto de 0
      containers:
        - name: api-container
          image: mi-registro.azurecr.io/mi-api:1.0.0
          ports:
            - containerPort: 8080
          resources:
            requests: # reserva para planificar el Pod y para el autoescalado
              cpu: 250m
              memory: 256Mi
            limits:
              memory: 512Mi
          securityContext:
            allowPrivilegeEscalation: false
            capabilities:
              drop: ["ALL"]
          # Hasta 10 + 30 x 5 = 160 s para arrancar
          startupProbe:
            httpGet:
              path: /health/live
              port: 8080
            initialDelaySeconds: 10
            periodSeconds: 5
            failureThreshold: 30
          # Reinicia tras 3 fallos consecutivos
          livenessProbe:
            httpGet:
              path: /health/live
              port: 8080
            periodSeconds: 10
            failureThreshold: 3
          # Retira del Service tras 2 fallos consecutivos
          readinessProbe:
            httpGet:
              path: /health/ready
              port: 8080
            periodSeconds: 10
            failureThreshold: 2
---
apiVersion: v1
kind: Service
metadata:
  name: mi-api
spec:
  selector:
    app: mi-api
  ports:
    - port: 80         # puerto del Service
      targetPort: 8080 # puerto del contenedor
```

Para probarlo en local (Docker Desktop, kind o minikube):

```bash
kubectl apply -f deployment.yaml
kubectl get pods -w
```

Con kind o minikube hay que cargar antes la imagen local (`kind load docker-image mi-api:1.0.0` o `minikube image load mi-api:1.0.0`).

Con `readOnlyRootFilesystem: true` hay que montar un volumen `emptyDir` en los directorios donde se escriba, como `/tmp`.

### 4.3. Laboratorio: manifiestos de B2BOrders

Crear la carpeta `k8s/` en la raíz de la solución.

#### `k8s/api-config.yaml`

Las URLs apuntan a nombres de servicio de Kubernetes, no a `localhost`.

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: b2borders-config
data:
  ASPNETCORE_ENVIRONMENT: "Production"
  # Cadena de conexión al servicio 'sqlserver' del clúster
  ConnectionStrings__DefaultConnection: "Server=sqlserver;Database=B2BOrders_K8s;User Id=sa;Password=Password_1234!;TrustServerCertificate=True;"
  # RabbitMQ
  EventBus__Host: "rabbitmq"
  EventBus__Username: "guest"
  EventBus__Password: "guest"
  EventBus__VirtualHost: "/"
  # Servicio de facturación
  Billing__BaseUrl: "http://billing-service"
```

> **Nota de revisión:** las contraseñas y cadenas de conexión deberían ir en un `Secret`, no en un `ConfigMap`. Estos valores son solo para el laboratorio.

#### `k8s/api-deployment.yaml`

```yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: b2borders-api
  labels:
    app: b2borders-api
spec:
  replicas: 2 # Alta disponibilidad
  selector:
    matchLabels:
      app: b2borders-api
  template:
    metadata:
      labels:
        app: b2borders-api
    spec:
      containers:
        - name: api
          image: b2borders-api:latest
          imagePullPolicy: IfNotPresent # 'Never' o 'IfNotPresent' para imagen local
          ports:
            - containerPort: 8080
          envFrom:
            - configMapRef:
                name: b2borders-config
          livenessProbe:
            httpGet:
              path: /health/live
              port: 8080
            initialDelaySeconds: 5
            periodSeconds: 15
          readinessProbe:
            httpGet:
              path: /health/ready
              port: 8080
            initialDelaySeconds: 10
            periodSeconds: 10
```

#### `k8s/api-service.yaml`

```yaml
apiVersion: v1
kind: Service
metadata:
  name: b2borders-api-service
spec:
  type: ClusterIP # Solo accesible dentro del clúster
  selector:
    app: b2borders-api
  ports:
    - protocol: TCP
      port: 80
      targetPort: 8080
```

#### Despliegue y verificación

```powershell
kubectl apply -f k8s/
kubectl get pods                          # Deben aparecer 2 Pods de b2borders-api
kubectl logs deployment/b2borders-api     # Si hay errores
```

Para que funcione por completo también hay que desplegar SQL Server y RabbitMQ en el clúster, o apuntar el ConfigMap a instancias externas.

---

## 5. Exposición con Ingress

> **Importante:** el controlador comunitario **ingress-nginx dejó de mantenerse en marzo de 2026** (sin versiones ni parches de seguridad). El laboratorio siguiente sirve para aprender en local; para producción se recomienda **Gateway API** (ver 6.4).

### 5.1. Conceptos clave

Los Services `ClusterIP` son privados. Un `LoadBalancer` por servicio es caro y consume una IP cada uno. El **Ingress** actúa como un router inteligente:

- Recibe el tráfico HTTP/HTTPS en una única IP.
- Según el dominio (`Host`), lo dirige al servicio interno (`api.b2borders.com` o `web.b2borders.com`).

El recurso `Ingress` es solo una regla; necesita un **Ingress Controller** (como NGINX) que vigile las reglas y configure el enrutamiento.

**Terminación TLS:**

1. El usuario llega por HTTPS al Ingress.
2. El Ingress descifra con el certificado guardado en un `Secret`.
3. Envía el tráfico por HTTP a la API.

Así la API no procesa el cifrado y los certificados se gestionan en un solo punto.

### 5.2. `k8s/api-ingress.yaml`

```yaml
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: b2borders-ingress
  annotations:
    kubernetes.io/ingress.class: nginx
    # Tamaño máximo del cuerpo de la petición
    nginx.ingress.kubernetes.io/proxy-body-size: "10m"
    # (Opcional) Reescritura de URL
    # nginx.ingress.kubernetes.io/rewrite-target: /$1
    # (Opcional) CORS, si no se gestiona en .NET
    # nginx.ingress.kubernetes.io/enable-cors: "true"
    # nginx.ingress.kubernetes.io/cors-allow-methods: "PUT, GET, POST, OPTIONS"
    # nginx.ingress.kubernetes.io/cors-allow-origin: "http://localhost:4200"
spec:
  # TLS comentado para el ejercicio local
  # tls:
  #   - hosts:
  #       - b2borders.local
  #     secretName: b2borders-tls-secret
  rules:
    - host: b2borders.local
      http:
        paths:
          - path: /
            pathType: Prefix
            backend:
              service:
                name: b2borders-api-service # Debe coincidir con api-service.yaml
                port:
                  number: 80 # Puerto del Service, no del contenedor
```

> **Nota de revisión:** la anotación `kubernetes.io/ingress.class` está obsoleta; se sustituye por `spec.ingressClassName: nginx`.

---

## 6. Patrones de despliegue avanzado

### 6.1. Evolución

Parar la versión antigua y arrancar la nueva (estrategia `Recreate`) provoca una interrupción. Los patrones *zero-downtime* gestionan el tráfico y el ciclo de vida de las instancias. La elección depende del riesgo aceptable, la complejidad de la infraestructura y la necesidad de probar en producción.

### 6.2. Rolling Update

Es la estrategia por defecto de un Deployment: crea Pods nuevos y, cuando superan la readiness, les envía tráfico y apaga los antiguos.

- `maxSurge`: Pods permitidos por encima de `replicas`.
- `maxUnavailable`: Pods que pueden faltar respecto a `replicas`.

Ambos admiten número o porcentaje (25 % por defecto; `maxSurge` redondea hacia arriba y `maxUnavailable` hacia abajo). Con `maxUnavailable: 0` la capacidad nunca baja, a costa de más recursos.

```yaml
spec:
  replicas: 4
  minReadySeconds: 10 # un Pod debe estar Ready 10 s para contar como disponible
  strategy:
    type: RollingUpdate
    rollingUpdate:
      maxSurge: 1       # máximo 5 Pods
      maxUnavailable: 0 # mínimo 4 disponibles
```

```bash
kubectl set image deployment/mi-api-distribuida api-container=mi-registro.azurecr.io/mi-api:1.1.0
kubectl rollout status deployment/mi-api-distribuida  # espera a que termine
kubectl rollout undo deployment/mi-api-distribuida    # vuelve a la revisión anterior
```

- **Ventaja:** apenas requiere recursos adicionales.
- **Inconvenientes:** la marcha atrás no es instantánea y las dos versiones conviven, así que la base de datos y los contratos deben ser retrocompatibles.
- Si los Pods nuevos nunca superan la readiness, el despliegue se detiene y la versión anterior sigue atendiendo.

`Recreate` (`strategy: { type: Recreate }`) elimina los Pods antiguos antes de crear los nuevos: hay interrupción, pero nunca conviven dos versiones.

### 6.3. Blue-Green

Dos entornos idénticos: **Blue** (actual, con todo el tráfico) y **Green** (nueva, aislada para validar). El tráfico se cambia de golpe y la marcha atrás es igual de inmediata. El coste es mantener capacidad para dos versiones completas.

Se implementa con dos Deployments (`version: blue` y `version: green`) y un Service cuyo selector decide:

```yaml
# Deployment Green (el de Blue es igual con "blue" y la imagen anterior)
apiVersion: apps/v1
kind: Deployment
metadata:
  name: pedidos-green
spec:
  replicas: 3
  selector:
    matchLabels:
      app: pedidos
      version: green
  template:
    metadata:
      labels:
        app: pedidos
        version: green
    spec:
      containers:
        - name: pedidos
          image: mi-registro.azurecr.io/pedidos:2.0.0
          ports:
            - containerPort: 8080
---
# Service de producción: hoy apunta a Blue
apiVersion: v1
kind: Service
metadata:
  name: pedidos
spec:
  selector:
    app: pedidos
    version: blue # cambiar a "green" para hacer el corte
  ports:
    - port: 80
      targetPort: 8080
```

```bash
kubectl patch service pedidos -p '{"spec":{"selector":{"app":"pedidos","version":"green"}}}'
```

- Un segundo Service (`pedidos-preview`) permite probar Green sin exponerlo.
- El selector debe incluir la versión; si no, el tráfico se reparte entre ambas.
- Blue no se elimina hasta dar Green por buena.

### 6.4. Canary

La versión nueva recibe una fracción del tráfico real (por ejemplo, 5 %). Se comparan errores, latencia y consumo; si van bien se sube (5 %, 25 %, 50 %, 100 %) y si empeoran se vuelve a 0.

**Formas de repartir el tráfico:**

- **Por réplicas:** un Service que abarca ambas versiones, con 9 réplicas estables y 1 canaria. Es aproximado y ligado al número de réplicas.
- **Por pesos en la capa de enrutamiento:** por porcentajes o cabeceras, independiente de las réplicas. Es la opción precisa para producción.

Tradicionalmente se usaba `Ingress` con anotaciones. El recurso sigue existiendo, pero ya no evoluciona; **Gateway API** es el estándar que lo sustituye y define el reparto por pesos sin anotaciones. La implementan Envoy Gateway, Istio, NGINX Gateway Fabric, Traefik y Cilium, entre otros. Un Service Mesh (Istio, Linkerd) también reparte tráfico interno. La automatización con Argo Rollouts se ve en el Tema 15.

#### Canary con Gateway API

- **GatewayClass:** el controlador instalado.
- **Gateway:** punto de entrada (puertos y protocolos), normalmente del equipo de plataforma.
- **HTTPRoute:** reglas de enrutamiento de la aplicación.

Se parte de dos Deployments (`v1`, `v2`) y dos Services (`pedidos-v1`, `pedidos-v2`) en el puerto 80.

```yaml
apiVersion: gateway.networking.k8s.io/v1
kind: Gateway
metadata:
  name: gateway-publico
spec:
  gatewayClassName: eg # GatewayClass del controlador instalado
  listeners:
    - name: http
      protocol: HTTP
      port: 80
---
apiVersion: gateway.networking.k8s.io/v1
kind: HTTPRoute
metadata:
  name: pedidos
spec:
  parentRefs:
    - name: gateway-publico
  hostnames:
    - api.midominio.com
  rules:
    - matches:
        - path:
            type: PathPrefix
            value: /
      backendRefs:
        - name: pedidos-v1 # estable
          port: 80
          weight: 90
        - name: pedidos-v2 # canaria
          port: 80
          weight: 10
```

1. El Gateway recibe las peticiones y aplica sus HTTPRoute.
2. Los pesos son relativos (peso / suma de pesos): 9 y 1 equivalen a 90 y 10. Un peso 0 deja de enviar tráfico.
3. Si v2 va bien, subir a 50/50 y luego 0/100 con `kubectl apply -f` (sin reiniciar Pods).
4. Si empeora, volver a 100/0.
5. Al terminar, eliminar el Deployment y el Service de v1.

Para practicar en local hay que instalar antes las CRD de Gateway API y un controlador. Con pesos 100/0 y 0/100 se consigue también un Blue-Green.

---

## 7. Despliegue en Azure

- **Azure Kubernetes Service (AKS):** Kubernetes gestionado. Se usan los mismos manifiestos con `kubectl`.

```bash
az aks get-credentials --resource-group <grupo> --name <cluster>
# Permiso de descarga desde Azure Container Registry sin contraseñas
az aks update --resource-group <grupo> --name <cluster> --attach-acr <registro>
```

- **Azure Container Apps:** contenedores sin gestionar el clúster. Cada cambio de imagen o configuración crea una revisión. En modo de revisiones múltiples, el tráfico se reparte por pesos que suman 100 (Canary o Blue-Green).

```bash
az containerapp ingress traffic set \
  --name pedidos-api --resource-group rg-pedidos \
  --revision-weight pedidos-api--v1=90 pedidos-api--v2=10
```

AKS ofrece todo el ecosistema de Kubernetes a cambio de operarlo; Container Apps simplifica la operación e incluye escalado y reparto por revisiones. En este curso todo se practica en local y las tareas de nube se entregan como manifiestos o comandos, sin desplegarlos.

---

## 8. Documentación del despliegue

Crear el archivo `docs/deployment-kubernetes-basics.md`:

````markdown
# Guía de Despliegue en Kubernetes - B2BOrders

Cómo desplegar la arquitectura de B2BOrders en un clúster de Kubernetes.

## Prerrequisitos
1. **Clúster Kubernetes** activo (Docker Desktop, Minikube, AKS, EKS).
2. **kubectl** instalado y configurado (`kubectl version`).
3. **Ingress Controller** (NGINX) instalado en el clúster.
   - *Docker Desktop:* activar Kubernetes en Settings e instalar el controlador aparte.
   - *Minikube:* `minikube addons enable ingress`.

## Estructura de archivos (/k8s)
| Archivo | Descripción |
| :--- | :--- |
| `api-config.yaml` | **ConfigMap**. Variables de entorno. |
| `api-deployment.yaml` | **Deployment**. Imagen, réplicas y sondas. |
| `api-service.yaml` | **Service (ClusterIP)**. Acceso interno. |
| `api-ingress.yaml` | **Ingress**. Acceso externo en `b2borders.local`. |

## Procedimiento

### 1. Aplicar la configuración
```bash
kubectl apply -f k8s/
```

### 2. Verificar el estado
```bash
kubectl get pods     # Running y Ready 1/1
kubectl get ingress  # Debe tener IP en ADDRESS
```

### 3. Configurar el DNS local
Editar `C:\Windows\System32\drivers\etc\hosts` (como administrador) en Windows,
o `/etc/hosts` en Linux/Mac, y añadir:

```text
127.0.0.1 b2borders.local
```

### 4. Validación final
- Health check: http://b2borders.local/health/live → 200 OK
- API: http://b2borders.local/orders/summary

## Limpieza
```bash
kubectl delete -f k8s/
```
````

> **Nota de revisión:** el cuadernillo 14.3 indicaba que Docker Desktop activa el Ingress Controller con una casilla. Esa casilla activa Kubernetes, no el controlador, y así se ha corregido en la guía.

---

## 9. Resolución de problemas

| Error / síntoma | Causa | Solución |
| :--- | :--- | :--- |
| Connection refused (127.0.0.1:xxx) | La API busca servicios en `localhost` dentro del contenedor | Usar nombres de servicio (`Server=sqlserver`) |
| Login failed / Cannot open database | La base de datos aún no existe | Añadir `EnsureCreatedAsync()` al *seed* y ejecutarlo una vez |
| MassTransit falla al arrancar | RabbitMQ no está desplegado o el host es incorrecto | Comprobar el servicio `rabbitmq` y `EventBus__Host=rabbitmq` |
| `image has non-numeric user (app)` | `USER app` junto con `runAsNonRoot: true` | Usar `USER $APP_UID` |
| Ingress sin ADDRESS | No hay Ingress Controller o no ha asignado IP | Desplegar el controlador; en la nube, esperar al LoadBalancer |
| 404 Not Found (NGINX) | No hay servicio para ese host o ruta | Verificar `host` en el YAML y el archivo `hosts` |
| 503 Service Unavailable | Los Pods no están `Ready` | `kubectl get pods`; revisar la readiness (a menudo, la base de datos) |
| Connection refused (puerto 80) | Nada escucha en el puerto 80 | Comprobar el Ingress Controller (namespace `ingress-nginx`) |
