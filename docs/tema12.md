# Tema 12: Seguridad en Arquitecturas Distribuidas: OAuth2, OpenID Connect y Zero Trust (.NET 10)

## Índice

**Manual teórico**
1. [Fundamentos de identidad y acceso](#1-fundamentos-de-identidad-y-acceso-en-arquitecturas-distribuidas)
2. [OAuth2 y OpenID Connect](#2-oauth2-y-openid-connect-estándares-de-seguridad)
3. [Diseño de sistemas de acceso seguro en .NET 10](#3-diseño-de-sistemas-de-acceso-seguro-en-net-10)
4. [Zero Trust](#4-zero-trust-reducción-de-la-superficie-de-ataque)
5. [Comunicación segura entre servicios (mTLS)](#5-comunicación-segura-entre-servicios-mtls)
6. [Gestión centralizada de secretos](#6-gestión-centralizada-de-secretos)
7. [Diseño de APIs seguras en ASP.NET Core 10](#7-diseño-de-apis-seguras-en-aspnet-core-10)

**Cuadernillos prácticos (proyecto B2BOrders)**
- [12.1 Autenticación JWT](#121-autenticación-jwt)
- [12.2 Autorización avanzada (RBAC)](#122-autorización-avanzada-rbac)
- [12.3 Gestión de secretos y defensa en profundidad](#123-gestión-de-secretos-y-defensa-en-profundidad)

**Cierre**
- [Notas de coherencia entre manual y cuadernillos](#notas-de-coherencia-entre-manual-y-cuadernillos)
- [Checklist final de seguridad](#checklist-final-de-seguridad)

---

# MANUAL TEÓRICO

## 1. Fundamentos de identidad y acceso en arquitecturas distribuidas

### 1.1. El paradigma de la seguridad moderna en .NET 10

- **Modelo perimetral ("castillo y foso"):** se asume que todo lo que está dentro de la red interna es confiable. Es insuficiente en microservicios y nube.
- En sistemas distribuidos los servicios se comunican por redes que no controlamos del todo, los usuarios acceden desde cualquier lugar y la infraestructura es efímera: **el perímetro de red desaparece y la identidad se convierte en el nuevo perímetro**.
- Cada solicitud, incluso la que viene de otro microservicio interno, debe ser **autenticada, autorizada y cifrada**.
- Se sustituye la confianza en la red por **delegación de acceso basada en tokens** y protocolos estándar. Las cookies siguen siendo adecuadas entre navegador y backend de una aplicación web, pero **APIs y servicios se autentican con tokens o certificados**.

### 1.2. Autenticación vs autorización

| | Autenticación (AuthN) | Autorización (AuthZ) |
|---|---|---|
| Pregunta | ¿**Quién** eres? | ¿**Qué** tienes permitido hacer? |
| Qué hace | Verifica la identidad (contraseñas, biometría, certificados) ante una autoridad de confianza | Determina si esa identidad puede acceder a un recurso o ejecutar una acción |
| En .NET 10 | Middleware de validación de tokens (delegado a OIDC) | Políticas (*Policies*) evaluadas en controladores o endpoints |

OAuth2 permite delegar a un cliente un acceso limitado (los *scopes*), pero **la decisión final sobre cada operación la toma la propia API** con sus políticas.

> ⚠️ Confundirlos genera vulnerabilidades críticas: permitir que un usuario acceda a datos de otro solo porque está autenticado es **IDOR** (en OWASP API: **BOLA**, ver 7.2).

---

## 2. OAuth2 y OpenID Connect: estándares de seguridad

### 2.1. OAuth2: delegación de autorización y flujos

- OAuth2 **no es un protocolo de autenticación**: es un marco de **delegación de autorización**.
- Evita que el usuario entregue usuario/contraseña a terceros: se autentica contra un **Servidor de Autorización**, que emite un **Access Token** a la aplicación cliente.
- Flujo estándar y más seguro para SPAs y móviles: **Authorization Code Flow con PKCE**.

**Flujo conceptual:**
1. El cliente redirige al usuario al Servidor de Autorización con un desafío criptográfico (PKCE).
2. El usuario se autentica y aprueba los permisos.
3. El servidor redirige de vuelta con un **código de autorización** temporal.
4. El cliente intercambia el código + verificador PKCE por un Access Token mediante petición directa al *token endpoint* (no por redirección).
5. El cliente usa el Access Token para consumir la API.

Así los tokens no viajan en la URL del navegador y PKCE impide que un código interceptado sirva a quien no generó el desafío.

**Quién hace el intercambio (paso 4):**

| Tipo de cliente | Ejemplo | Intercambio |
|---|---|---|
| **Confidencial** | Aplicación web con servidor (MVC, Razor Pages) | Lo hace el servidor, autenticándose con secreto o certificado. Los tokens nunca llegan al navegador |
| **Público** | SPA pura o app móvil | Lo hace el navegador/dispositivo, protegido solo por PKCE. En una SPA los tokens quedan expuestos a cualquier script (p. ej. tras un XSS) |

**Patrón BFF (Backend For Frontend)** recomendado para SPAs: un pequeño backend del mismo sitio actúa como cliente confidencial, hace el intercambio y guarda los tokens; el navegador solo recibe una **cookie de sesión `HttpOnly`, `Secure` y `SameSite`**. El BFF añade el Access Token al reenviar las llamadas a las APIs.

### 2.2. OpenID Connect (OIDC): la capa de identidad

- OAuth2 no da información estándar sobre quién es el usuario. **OIDC** es una capa de identidad construida sobre OAuth2.
- Introduce el **ID Token** (siempre JWT), destinado a la **aplicación cliente** (el Access Token está destinado a la API).
- Contiene claims estandarizadas: `sub`, nombre, correo, momento de autenticación.

### 2.3. Anatomía y ciclo de vida de los tokens

| Token | Para qué | Formato | Vida |
|---|---|---|---|
| **Access Token** | "Llave" que el cliente presenta a la API | Suele ser JWT (OAuth2 no lo exige). La API lo valida verificando su firma, sin consultar al servidor de autorización | Corta (minutos; la fija cada IdP) |
| **ID Token** | "Tarjeta de identificación" del usuario para el cliente | Siempre JWT | **Nunca debe enviarse a la API** |
| **Refresh Token** | Pedir nuevos Access Tokens sin re-login | Suele ser opaco (puede ser JWT); solo tiene significado para el Servidor de Autorización | Larga (días/semanas). Si se roba, el atacante genera Access Tokens indefinidamente: almacenarlo muy seguro y usar **rotación** (cada uso invalida el anterior) |

### 2.4. Claims y scopes

**Scopes:** delimitan lo que **la aplicación cliente** está autorizada a hacer en nombre del usuario (`orders.read`, `orders.write`). Formato según IdP: lo habitual es un único claim `scope` (o `scp` en Entra ID) con valores separados por espacios; algunos IdP emiten un claim por scope. Un administrador que use una app de solo lectura tendrá un token solo con `orders.read`.

**Claims:** pares clave-valor dentro del JWT sobre la entidad autenticada. Tres tipos:
- **Registradas** (RFC): `iss` (emisor), `sub` (sujeto), `aud` (audiencia), `exp` (expiración).
- **Públicas** (registros como IANA): `email`, `name`, `given_name`.
- **Privadas** (de la organización): `tenant_id`, `department`, `role`.

Una autorización robusta evalúa **scopes** (¿el cliente puede hacer esto?) y **claims** (¿el usuario tiene los privilegios de negocio?).

---

## 3. Diseño de sistemas de acceso seguro en .NET 10

### 3.1. Arquitectura con IdP centralizado

Implementar autenticación y gestión de usuarios en cada servicio es un **antipatrón** (duplicación, inconsistencias, coste). Se centraliza en un **Proveedor de Identidad (IdP)**: Microsoft Entra ID, Auth0, Duende IdentityServer, Keycloak…

1. Los clientes nunca envían credenciales a las APIs de negocio; redirigen al IdP.
2. El IdP autentica, evalúa políticas, pide consentimiento y emite los tokens (Access, ID, Refresh).
3. El cliente envía `Authorization: Bearer <token>` a los microservicios.
4. Los microservicios confían en el IdP: validan criptográficamente que el token fue emitido por él, no ha expirado y va dirigido a ellos; luego aplican su autorización.

Los microservicios quedan **stateless** y escalan de forma independiente, sin consultar una base de sesiones.

### 3.2. Validación de tokens en APIs y gateways

El JWT está firmado asimétricamente (típicamente **RS256**), por lo que la validación es local y descentralizada:

1. **Descubrimiento de claves:** el servicio consulta `.well-known/openid-configuration` para obtener las claves públicas (**JWKS**). ASP.NET Core cachea y refresca periódicamente; no se consulta al IdP en cada petición.
2. **Verificación de firma:** garantiza emisor legítimo y token no alterado.
3. **Claims registradas:** `exp` (no expirado), `iss` (emisor esperado), `aud` (audiencia = esta API).
4. **Evaluación de políticas:** se construye el `ClaimsPrincipal` y el motor de autorización evalúa las políticas de negocio.

### 3.3. Ejemplo práctico: validación JWT en .NET 10

Paquete NuGet: `Microsoft.AspNetCore.Authentication.JwtBearer` (no viene en la plantilla de API).

**Paso 1: `Program.cs`**

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// 1. Autenticación
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // URL base del IdP: de su documento de descubrimiento se obtienen
        // el emisor válido y las claves públicas de firma
        options.Authority = builder.Configuration["Identity:Authority"];

        // Identificador de esta API (audiencia esperada en el claim 'aud')
        options.Audience = builder.Configuration["Identity:Audience"];

        // Conservar los nombres originales de los claims del JWT ('sub', 'role', 'scope', 'scp').
        // Con el valor por defecto (true) algunos se renombran a tipos largos de ClaimTypes.
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            NameClaimType = "sub",
            RoleClaimType = "role", // en Entra ID los roles de aplicación llegan en 'roles'
            // Tolerancia para pequeñas diferencias de reloj entre servidores
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

// 2. Autorización mediante políticas
builder.Services.AddAuthorization(options =>
{
    // Política por defecto para endpoints sin [Authorize] explícito: usuario autenticado
    options.FallbackPolicy = options.DefaultPolicy;

    // Scope delegado al cliente
    options.AddPolicy("RequireOrdersWriteScope", policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.HasScope("orders.write")));

    // Rol de negocio del usuario (usa RoleClaimType = "role")
    options.AddPolicy("RequireAdminRole", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole("Administrator"));
});

builder.Services.AddControllers();
var app = builder.Build();

// 3. Pipeline HTTP
app.UseHttpsRedirection();
// El orden es crítico: primero Autenticación, luego Autorización
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
```

Notas:
- Con `Authority` no hace falta repetir `ValidIssuer` ni las claves: el middleware las toma del documento de descubrimiento y las cachea.
- En **Keycloak**, el claim `aud` solo incluye la API si se configura un *audience mapper* para ese cliente.

**Comprobar un scope correctamente.** `RequireClaim("scope", "orders.write")` exige un claim cuyo valor sea *exactamente* ese, y depende del IdP: Keycloak emite un único `scope` con valores separados por espacios; Entra ID usa `scp` con el mismo formato; Duende puede emitir un claim por scope. Hay que **separar los valores y compararlos uno a uno** (buscar el texto en la cadena completa daría falsos positivos: `orders.write` está dentro de `orders.write.all`):

```csharp
using System.Security.Claims;

public static class ScopeClaims
{
    public static bool HasScope(this ClaimsPrincipal user, string scope) =>
        user.FindAll("scope").Concat(user.FindAll("scp"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope, StringComparer.Ordinal);
}
```

**Paso 2: políticas en controladores**

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/[controller]")]
public class OrdersController : ControllerBase
{
    // Requiere autenticación básica (FallbackPolicy)
    [HttpGet]
    public IActionResult GetOrders() => Ok(new { Message = "Lista de pedidos devuelta correctamente." });

    // Requiere que el cliente tenga el scope 'orders.write'
    [HttpPost]
    [Authorize(Policy = "RequireOrdersWriteScope")]
    public IActionResult CreateOrder() => Ok(new { Message = "Pedido creado con éxito." });

    // Requiere que el usuario tenga el rol 'Administrator'
    [HttpDelete("{id}")]
    [Authorize(Policy = "RequireAdminRole")]
    public IActionResult DeleteOrder(int id) => Ok(new { Message = $"Pedido {id} eliminado por un administrador." });
}
```

Con **Minimal APIs**: `.RequireAuthorization("RequireOrdersWriteScope")`; `.AllowAnonymous()` excluye un endpoint de la política por defecto.

**Análisis:**
- `AddJwtBearer` valida firma, emisor, audiencia y vigencia (**autenticación**): token ausente/inválido/expirado → **401 Unauthorized**.
- Las políticas evalúan claims y scopes (**autorización**): token válido pero sin cumplir la política → **403 Forbidden**.

**Sobre `ClockSkew`:** el valor por defecto es 5 minutos (un token se acepta hasta 5 min tras su `exp`). Ponerlo a `TimeSpan.Zero` parece más seguro, pero cualquier desviación de reloj produce 401 esporádicos. Lo habitual es **30-60 segundos** y relojes sincronizados.

---

## 4. Zero Trust: reducción de la superficie de ataque

### 4.1. Principios

Zero Trust asume que **la red, interna o externa, siempre es hostil**. La confianza nunca se otorga por ubicación de red (estar en una VPC o subred privada).

1. **Verificar explícitamente:** toda solicitud se autentica y autoriza con todos los datos disponibles (identidad de usuario y servicio, ubicación, estado del dispositivo, anomalías). No basta validar en el API Gateway: **cada microservicio interno debe revalidar**.
2. **Menor privilegio (Least Privilege):** solo los permisos estrictamente necesarios y el tiempo necesario (*Just-In-Time*, *Just-Enough-Access*).
3. **Asumir la brecha (Assume Breach):** diseñar como si el atacante ya estuviera dentro: segmentar la red, **cifrar todo el tráfico** (incluso dentro del clúster), telemetría para detectar anomalías y mecanismos rápidos de revocación y rotación.

### 4.2. Zero Trust en ecosistemas distribuidos

- OAuth2/OIDC protegen el tráfico **Norte-Sur** (usuarios → APIs). Zero Trust exige proteger también el **Este-Oeste** (servicio ↔ servicio): el Servicio B no debe confiar en A por venir de la misma red; A debe demostrar su identidad.

Dos enfoques en .NET 10:

| Enfoque | Descripción |
|---|---|
| **JWT servicio a servicio (Client Credentials Flow)** | A pide un token al IdP con sus credenciales (Client ID + secreto o, mejor, certificado) y lo envía a B, que lo valida como cualquier Access Token (audiencia, scopes). Adecuado cuando no hay usuario final |
| **mTLS** | La identidad se valida en la capa de transporte con certificados, sin tokens de aplicación. Habitual con un **Service Mesh** (Istio, Linkerd), que lo aplica de forma transparente; también implementable en la aplicación (5.2) |

---

## 5. Comunicación segura entre servicios (mTLS)

### 5.1. Autenticación mutua mediante certificados

- **TLS unidireccional:** el cliente verifica el certificado del servidor y se cifra el canal, pero el servidor no sabe quién es el cliente a nivel de red.
- **mTLS:** tras verificar al servidor, este **solicita al cliente su propio certificado**; ambos validan el del otro contra una **CA de confianza**.

Beneficios alineados con Zero Trust:
1. **Cifrado en tránsito** (protege frente a Man-in-the-Middle dentro de la red).
2. **Identidad criptográfica fuerte:** el servidor sabe qué servicio le llama y puede rechazar conexiones no autorizadas **antes** de procesar la petición HTTP.

### 5.2. Ejemplo práctico: mTLS en Kestrel

Supone una CA interna que emitió los certificados de los servicios, con su certificado público disponible (p. ej. `certs/internal-ca.crt`). Paquete NuGet: `Microsoft.AspNetCore.Authentication.Certificate`.

```csharp
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.Certificate;
using Microsoft.AspNetCore.Server.Kestrel.Https;

var builder = WebApplication.CreateBuilder(args);

// Certificado público de la CA interna (X509CertificateLoader existe desde .NET 9 y
// sustituye a los constructores de X509Certificate2 que cargaban archivos, ahora obsoletos)
var internalCa = X509CertificateLoader.LoadCertificateFromFile(
    builder.Configuration["Mtls:CaCertificatePath"]!);

// 1. Kestrel exige que el cliente presente un certificado en el handshake TLS
builder.WebHost.ConfigureKestrel(options =>
{
    options.ConfigureHttpsDefaults(https =>
    {
        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        // La cadena se valida contra la CA interna en AddCertificate (paso 2).
        // Sin esta línea, Kestrel rechazaría los certificados de una CA que no esté
        // en el almacén de confianza del sistema.
        https.AllowAnyClientCertificate();
    });
});

// 2. Autenticación por certificado a nivel de aplicación
builder.Services.AddAuthentication(CertificateAuthenticationDefaults.AuthenticationScheme)
    .AddCertificate(options =>
    {
        options.AllowedCertificateTypes = CertificateTypes.Chained; // nada de autofirmados
        // La cadena debe terminar en NUESTRA CA, no en cualquier raíz del sistema
        options.ChainTrustValidationMode = X509ChainTrustMode.CustomRootTrust;
        options.CustomTrustStore.Add(internalCa);

        // Comprobación de revocación (valores por defecto, explícitos para que se vean)
        options.RevocationMode = X509RevocationMode.Online;
        options.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        options.ValidateValidityPeriod = true;

        options.Events = new CertificateAuthenticationEvents
        {
            // Solo se ejecuta si el certificado ha superado todas las validaciones anteriores
            OnCertificateValidated = context =>
            {
                // Nombre común (CN) del certificado: identifica al servicio que llama
                var serviceName = context.ClientCertificate.GetNameInfo(X509NameType.SimpleName, false);
                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, context.ClientCertificate.Thumbprint,
                        ClaimValueTypes.String, context.Options.ClaimsIssuer),
                    new Claim(ClaimTypes.Name, serviceName, ClaimValueTypes.String,
                        context.Options.ClaimsIssuer)
                };
                context.Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, context.Scheme.Name));
                context.Success();
                return Task.CompletedTask;
            },
            OnAuthenticationFailed = context =>
            {
                context.Fail("Certificado de cliente no válido.");
                return Task.CompletedTask;
            }
        };
    });

// 3. Autorización: solo el servicio de facturación puede llamar a este endpoint
builder.Services.AddAuthorization(options =>
    options.AddPolicy("OnlyBillingService", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim(ClaimTypes.Name, "BillingService")));

var app = builder.Build();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapPost("/internal/invoices", () => Results.Accepted())
   .RequireAuthorization("OnlyBillingService");

app.Run();
```

**Análisis: dos capas de seguridad**
1. **Transporte:** con `RequireCertificate`, Kestrel rechaza en el handshake cualquier conexión sin certificado de cliente, antes de que llegue ninguna petición HTTP. Como la CA es interna, `AllowAnyClientCertificate()` deja la comprobación de cadena al paso siguiente.
2. **Aplicación:** `AddCertificate` valida vigencia, uso de autenticación de cliente, cadena hasta la CA interna (`CustomRootTrust` + `CustomTrustStore`) y no revocación. Si todo es correcto, `OnCertificateValidated` construye el `ClaimsPrincipal`. **Si falla, el esquema de certificado responde `403 Forbidden` y no `401`** (la autenticación se decide al establecer TLS y ya no se puede pedir otra credencial). Un certificado válido de otro servicio llega autenticado pero no cumple la política: también `403`.

**Alternativa: rechazar en el propio handshake** (sustituyendo `AllowAnyClientCertificate()`):

```csharp
https.ClientCertificateValidation = (certificate, _, _) =>
{
    using var chain = new X509Chain();
    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
    chain.ChainPolicy.CustomTrustStore.Add(internalCa);
    chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
    return chain.Build(certificate); // false: se corta la conexión TLS
};
```

> ⚠️ **No basta con mirar el emisor como texto.** `certificate.Issuer.Contains("InternalServicesCA")` es inseguro: cualquiera puede generar un certificado cuyo campo Issuer contenga ese texto, y se ignoran los errores de cadena y revocación. **La confianza se basa en la cadena criptográfica hasta una CA concreta.**

**Consideraciones prácticas:**
- `RevocationMode.Online` consulta CRL u OCSP: la CA interna debe publicarlos y ser alcanzables.
- Si un proxy inverso o balanceador termina TLS antes de la aplicación, el certificado no llega a Kestrel: reenviarlo en cabecera (`UseCertificateForwarding`) o delegar la validación en ese componente.
- En Kubernetes con service mesh (Istio, Linkerd) el mTLS suele gestionarlo el propio mesh, sin código.

---

## 6. Gestión centralizada de secretos

### 6.1. El problema de los secretos distribuidos

Secretos: cadenas de conexión, claves de API, contraseñas, certificados privados, claves criptográficas.

- **Antipatrón:** *hardcodearlos* o dejarlos en `appsettings.json` en texto plano. Una vez en Git, **se consideran comprometidos de forma permanente** (el historial es inmutable).
- **Variables de entorno:** mejor que el código, pero cualquier proceso del host puede leerlas, se imprimen por accidente en logs de diagnóstico y los administradores deben conocer los secretos para inyectarlos.
- Zero Trust exige acceso a secretos **controlado, auditado y limitado en el tiempo**.

### 6.2. Bóvedas de secretos y rotación

Herramientas: **Azure Key Vault, HashiCorp Vault, AWS Secrets Manager.**

1. **Separación de responsabilidades:** los desarrolladores no conocen los secretos de producción.
2. **Control de acceso granular:** qué microservicio lee qué secreto, con **identidades gestionadas** en lugar de contraseñas.
3. **Auditoría completa:** cada acceso queda registrado.
4. **Rotación automatizada** sin intervención humana ni redespliegue. Para usar el valor nuevo sin reiniciar, la aplicación debe releer la configuración (6.3).

En .NET 10 la integración se hace en el **proveedor de configuración**: la app se autentica contra la bóveda con su propia identidad (sin usar un secreto para obtener otro), descarga los valores y los expone mediante `IConfiguration` e `IOptions`.

### 6.3. Ejemplo práctico: Azure Key Vault en .NET 10

En desarrollo los secretos vienen del **Secret Manager** y la bóveda solo se usa en producción. La app se autentica con **Managed Identities** (el entorno, p. ej. App Service, Container Apps o AKS, asigna una identidad y `Azure.Identity` la usa sin credenciales en código ni configuración).

Paquetes: `Azure.Extensions.AspNetCore.Configuration.Secrets` (`AddAzureKeyVault`) y `Azure.Identity`.

**Desarrollo local:**

```bash
dotnet user-secrets init
dotnet user-secrets set "Database:ConnectionString" "Server=localhost;Database=Billing;..."
```

`WebApplication.CreateBuilder` carga estos secretos automáticamente en `Development`.

**`Program.cs`:**

```csharp
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;

var builder = WebApplication.CreateBuilder(args);

// 1. URL de la bóveda desde configuración no sensible
string? keyVaultUrl = builder.Configuration["KeyVault:Url"];

if (builder.Environment.IsProduction() && !string.IsNullOrEmpty(keyVaultUrl))
{
    // 2. En Azure: identidad administrada asignada por el sistema.
    // Este tipo concreto evita que se elija por sorpresa otra credencial disponible.
    var credential = new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);

    // 3. Key Vault como proveedor de configuración, releído cada 5 minutos
    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUrl),
        credential,
        new AzureKeyVaultConfigurationOptions
        {
            ReloadInterval = TimeSpan.FromMinutes(5) // por defecto es null: sin recarga
        });
}

// 4. Opciones enlazadas a configuración: IOptionsMonitor verá los valores recargados.
// El secreto "Database--ConnectionString" de la bóveda se convierte en "Database:ConnectionString".
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));

var app = builder.Build();

// Endpoint de prueba (NUNCA devolver el valor de un secreto)
app.MapGet("/api/status", (Microsoft.Extensions.Options.IOptionsMonitor<DatabaseOptions> db) =>
    Results.Ok(new
    {
        Status = "Running",
        HasDatabaseConnection = !string.IsNullOrEmpty(db.CurrentValue.ConnectionString)
    }));

app.Run();

public class DatabaseOptions
{
    public string ConnectionString { get; set; } = string.Empty;
}
```

**Análisis:**
- **Credencial por entorno:** `DefaultAzureCredential` prueba una cadena de credenciales (variables de entorno, identidad administrada, Azure CLI, Visual Studio…). Es cómoda en desarrollo, pero en producción Microsoft recomienda una credencial concreta (`ManagedIdentityCredential`).
- **Nombres:** Key Vault no admite `:` en nombres de secreto; el proveedor convierte `--` en `:`.
- **Rotación:** sin `ReloadInterval` los secretos se leen solo al arrancar. Con él, el código debe leer vía `IOptionsMonitor<T>` (o `IOptionsSnapshot<T>` en servicios scoped), no copiar el valor una vez. Un pool de conexiones ya creado puede necesitar lógica propia de renovación.
- **Permisos:** la identidad administrada solo necesita permiso de **lectura de secretos** en esa bóveda (menor privilegio).

---

## 7. Diseño de APIs seguras en ASP.NET Core 10

Autenticación y políticas por rol/scope son necesarias, pero no suficientes.

### 7.1. OWASP API Security Top 10 (edición 2023)

| Código | Riesgo | Medida en ASP.NET Core |
|---|---|---|
| API1 | Autorización rota a nivel de objeto (BOLA, antes IDOR) | Autorización por recurso (7.2) |
| API2 | Autenticación rota | Validación completa del token (3.3) |
| API3 | Autorización rota a nivel de propiedad | DTOs de entrada y salida explícitos; no enlazar ni devolver entidades completas |
| API4 | Consumo de recursos sin restricciones | Rate limiting (7.3), tamaños máximos, paginación |
| API5 | Autorización rota a nivel de función | Políticas por endpoint; `FallbackPolicy` |
| API6 | Acceso sin restricciones a flujos de negocio sensibles | Límites específicos por flujo (compras, altas) |
| API7 | SSRF | No construir URL de destino con datos del cliente sin lista de destinos permitidos |
| API8 | Configuración de seguridad incorrecta | HTTPS, CORS restrictivo (7.4), errores sin detalles internos |
| API9 | Inventario de APIs deficiente | Versionado y retirada de versiones antiguas |
| API10 | Consumo inseguro de APIs de terceros | Validar y limitar lo que se recibe de otros servicios |

### 7.2. Autorización por recurso (BOLA/IDOR)

Una política por rol o scope decide si se puede usar un endpoint, **no si se puede acceder a un objeto concreto**. Si `GET /api/orders/{id}` solo exige autenticación, cualquiera lee pedidos ajenos cambiando el número. La comprobación se hace **con el recurso ya cargado**, mediante un handler de autorización basado en recurso:

```csharp
using Microsoft.AspNetCore.Authorization;

public record Order(int Id, string CustomerId, decimal Total);

public class OrderOwnerRequirement : IAuthorizationRequirement { }

// Se cumple si el usuario es el dueño del pedido o tiene el rol de soporte
public class OrderOwnerHandler : AuthorizationHandler<OrderOwnerRequirement, Order>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, OrderOwnerRequirement requirement, Order order)
    {
        var userId = context.User.FindFirst("sub")?.Value;
        if (userId == order.CustomerId || context.User.IsInRole("Support"))
            context.Succeed(requirement);

        return Task.CompletedTask; // sin Succeed, la política no se cumple
    }
}
```

```csharp
// Program.cs (necesita además using System.Security.Claims; para ClaimsPrincipal)
builder.Services.AddSingleton<IAuthorizationHandler, OrderOwnerHandler>();
builder.Services.AddAuthorization(options =>
    options.AddPolicy("OrderOwner", policy => policy.AddRequirements(new OrderOwnerRequirement())));

// IOrderRepository: repositorio de la aplicación con FindAsync(int) que devuelve Order?
app.MapGet("/api/orders/{id:int}", async (int id, IOrderRepository orders,
    IAuthorizationService authorization, ClaimsPrincipal user) =>
{
    var order = await orders.FindAsync(id);
    if (order is null) return Results.NotFound();

    var result = await authorization.AuthorizeAsync(user, order, "OrderOwner");
    return result.Succeeded ? Results.Ok(order) : Results.NotFound();
});
```

Si el usuario no tiene acceso se puede responder `403` (`Results.Forbid()`) o `404`. El `404` evita revelar que el identificador existe; lo importante es que **la decisión sea la misma en todos los endpoints**.

### 7.3. Limitación de peticiones (Rate Limiting)

Medida de seguridad frente a API4 y API6 (se trata en detalle en el tema 13): impide abusos y el sondeo masivo de identificadores. Para que el límite sea **por cliente** se usa una política con partición:

```csharp
using System.Threading.RateLimiting;

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Un contador por usuario autenticado; las peticiones anónimas comparten el de su IP
    options.AddPolicy("per-user", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.FindFirst("sub")?.Value
                          ?? httpContext.Connection.RemoteIpAddress?.ToString()
                          ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// Después de la autenticación, para que HttpContext.User ya esté disponible
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapPost("/api/orders", () => Results.Accepted()).RequireRateLimiting("per-user");
```

### 7.4. CORS

Indica a los **navegadores** qué orígenes web pueden llamar a la API desde JavaScript. **No protege frente a clientes que no son navegadores** (una herramienta de línea de comandos ignora CORS), así que no sustituye a la autenticación; impide que una web ajena use la API desde el navegador de la víctima.

```csharp
builder.Services.AddCors(options =>
    options.AddPolicy("spa", policy => policy
        .WithOrigins("https://app.example.com") // orígenes concretos, nunca "*" con credenciales
        .WithMethods("GET", "POST")
        .WithHeaders("Authorization", "Content-Type")));

app.UseCors("spa"); // antes de UseAuthentication y UseAuthorization
```

ASP.NET Core no permite combinar `AllowAnyOrigin()` con `AllowCredentials()`: la configuración lanza una excepción.

### 7.5. Novedades de seguridad en ASP.NET Core 10

- **401/403 en endpoints de API con cookies:** antes redirigían al login incluso llamados por JavaScript. Ahora los endpoints reconocidos como API (`[ApiController]`, Minimal APIs que leen/escriben JSON, `TypedResults`, SignalR) devuelven directamente `401`/`403`. Para redirigir, configurar `OnRedirectToLogin` y `OnRedirectToAccessDenied`.
- **Passkeys en ASP.NET Core Identity** (WebAuthn/FIDO2): sustituyen la contraseña por credenciales del dispositivo. La plantilla Blazor Web App incluye su gestión e inicio de sesión.
- **Métricas de autenticación y autorización** (`Microsoft.AspNetCore.Authentication`, `Microsoft.AspNetCore.Authorization`), p. ej. `aspnetcore.authorization.attempts`, útiles para detectar abusos con las técnicas del tema 11.

---

# CUADERNILLOS PRÁCTICOS (Bloque 12: Seguridad)

Proyecto de práctica: **B2BOrders**.

---

## 12.1 Autenticación JWT

**Duración:** 15-20 min | **Nivel:** Intermedio

**Objetivo:** proteger la API para que solo usuarios con credenciales válidas puedan crear pedidos, implementando JWT (Bearer Token) y un endpoint de Login.

### Conceptos clave

1. **Authentication:** "¿Quién eres?". Lo hace el middleware `UseAuthentication`, que valida el token JWT.
2. **Authorization:** "¿Qué puedes hacer?". Lo hace `UseAuthorization`, verificando si el usuario autenticado tiene permiso para el recurso.
3. **JWT:** estándar para compartir información de identidad firmada digitalmente. Si el servidor firma con su "Secreto", puede confiar en el token al volver sin consultar la base de usuarios cada vez.

### Laboratorio 1: Configuración (Infrastructure)

**1. `appsettings.json`**

```json
"Jwt": {
  "Key": "ClaveSuperSecretaParaDesarrollo_123456!", // Mínimo 16 caracteres
  "Issuer": "B2BOrders.Api",
  "Audience": "B2BOrders.Client"
}
```

**2. `Program.cs` (servicios)**

```csharp
// Leer config
var jwtSettings = builder.Configuration.GetSection("Jwt");
var jwtKey = Encoding.ASCII.GetBytes(jwtSettings["Key"]);

// Registrar Auth
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwtKey),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],
            ValidateLifetime = true
        };
    });

builder.Services.AddAuthorization(); // Habilita la seguridad
```

**3. `Program.cs` (middleware): ¡el orden es vital! Debe ir antes de los endpoints.**

```csharp
app.UseHttpsRedirection();
app.UseAuthentication();  // 1. Lee la credencial
app.UseAuthorization();   // 2. Comprueba el acceso
app.UseMiddleware<CorrelationIdMiddleware>();
```

### Laboratorio 2: Proteger endpoints

Archivo: `OrdersEndpoints.cs`

```csharp
app.MapPost("/orders", ...)
   .RequireAuthorization(); // Solo pasa si hay Token válido
```

### Análisis del error: ¿por qué falló el Login?

```
BadHttpRequestException: Required parameter "string username" was not provided from query string.
```

**Causa.** El *binding* por defecto de las Minimal APIs:
1. **Tipos complejos** (clases/records): se buscan en el **Body (JSON)**.
2. **Tipos primitivos** (`string`, `int`, `bool`): se buscan en la **Route o Query String**.

```csharp
// ERROR: .NET espera ?username=...&password=... en la URL
app.MapPost("/login", (string username, string password) => ...);
```

Al enviar JSON desde Postman, .NET ignoró el cuerpo, buscó `username` en la URL y lanzó la excepción.

**Solución:** envolver los parámetros en un DTO para obligar a leer el JSON del cuerpo.

```csharp
// 1. DTO
internal record LoginRequest(string Username, string Password);

// 2. Tipo complejo -> .NET lee el Body JSON automáticamente
app.MapPost("/login", (LoginRequest request, IConfiguration config) =>
{
    if (request.Username == "admin" ...) // ...
});
```

### Laboratorio 3: Endpoint de Login final

Archivo: `Program.cs`

```csharp
internal record LoginRequest(string Username, string Password);
// ...
app.MapPost("/login", ([FromBody] LoginRequest request, IConfiguration config) =>
{
    if (request.Username == "admin" && request.Password == "password")
    {
        // 1. Recuperar secretos
        var key = Encoding.UTF8.GetBytes(config["Jwt:Key"]!);

        // 2. Definir Claims (datos del usuario dentro del token)
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, request.Username),
            new Claim("Id", "1")
        };

        // 3. Firmar el token
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(1),
            Issuer = config["Jwt:Issuer"],
            Audience = config["Jwt:Audience"],
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(key),
                SecurityAlgorithms.HmacSha256Signature)
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);

        return Results.Ok(new { Token = tokenHandler.WriteToken(token) });
    }

    return Results.Unauthorized();
});
```

### Checklist del cuadernillo

- [ ] **Config:** `appsettings.json` tiene la sección `Jwt`.
- [ ] **Services:** `AddAuthentication` y `AddAuthorization` registrados.
- [ ] **Pipeline:** `UseAuthentication` antes de `UseAuthorization`.
- [ ] **Postman:**
  - `POST /orders` sin token → `401 Unauthorized`.
  - `POST /login` con JSON → devuelve token.
  - `POST /orders` con Bearer Token → `201 Created`.

---

## 12.2 Autorización avanzada (RBAC)

**Duración:** 15 min | **Nivel:** Intermedio-Alto

**Objetivo:** control de acceso donde no basta con tener "llave" (token): importa **quién eres (Rol)** y **qué permisos tienes (Scope)**.

### Conceptos clave

1. **Claims:** datos incrustados en el token (`role: Admin`, `email: juan@empresa.com`). El servidor confía porque el token está firmado.
2. **Policies:** reglas lógicas definidas en `Program.cs`. En lugar de esparcir `if (user.IsAdmin)`, se crea una política `"AdminOnly"` reutilizable.
3. **Scopes:** permisos granulares (lectura, escritura, borrado). Fundamentales cuando la API la consumen otras máquinas o clientes (M2M).

### Laboratorio 1: Definir las "cerraduras" (Policies)

Archivo: `Program.cs`

```csharp
// 1. Limpiar el mapeo de claims (¡Truco Pro!)
// Evita que .NET transforme "role" en una URL larga de Microsoft
JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

builder.Services.AddAuthorization(options =>
{
    // Política 1: basada en ROL (RBAC). Requiere "role": "Admin"
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole("Admin"));
    // Nota: si limpiaste el mapa, RequireRole busca el claim "role" o "http://.../role"

    // Política 2: basada en SCOPE (Claims). Requiere "scope": "orders.read"
    options.AddPolicy("OrdersRead", policy =>
        policy.RequireClaim("scope", "orders.read"));
});
```

### Laboratorio 2: Crear las "llaves" (Login)

El endpoint de Login inyecta estos datos en el token al crearlo.

Archivo: `Program.cs` (endpoint `/login`)

```csharp
app.MapPost("/login", (...) =>
{
    // ... validación de usuario/pass ...
    var claims = new List<Claim>
    {
        new Claim("sub", "1"),                       // Subject (ID del usuario)
        new Claim("name", loginRequest.Username)
    };

    if (loginRequest.Username == "admin")
    {
        // El Admin tiene el ROL supremo y TODOS los scopes
        claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        claims.Add(new Claim("scope", "orders.read"));
        claims.Add(new Claim("scope", "orders.delete"));
    }
    else
    {
        // El usuario normal NO tiene rol Admin y SOLO lee
        claims.Add(new Claim(ClaimTypes.Role, "User"));
        claims.Add(new Claim("scope", "orders.read"));
    }

    // ... firma y retorno del token ...
});
```

### Laboratorio 3: Cerrar las puertas (Endpoints)

Archivo: `OrdersEndpoints.cs`

```csharp
// GET /orders/summary -> accesible para todos los que puedan LEER
app.MapGet("/orders/summary", ...)
   .RequireAuthorization("OrdersRead");

// DELETE /orders/{id} -> exclusivo para ADMINS
// Importante: restricción de tipo {id:int} para evitar conflictos de ruta
app.MapDelete("/orders/{id:int}", async (int id) =>
{
    return Results.Ok(new { Message = $"Pedido {id} eliminado" });
})
.RequireAuthorization("AdminOnly");
```

### Análisis forense: ¿por qué pude borrar con el usuario "User"?

Durante la práctica se reportó que el token de usuario permitió borrar un pedido: una vulnerabilidad grave o un falso positivo. Causas probables:

1. **Reutilización de token (la más común).**
   - *Síntoma:* en Postman, login como Admin y luego como User, pero la variable `{{token}}` no se actualizó o no se pegó en la pestaña *Authorization* del DELETE.
   - *Verificación:* copiar el token usado y pegarlo en **jwt.io**; si el payload tiene `"role": "Admin"`, se usó la llave maestra sin querer.
2. **Confusión de claims (the Microsoft way).**
   - *Síntoma:* .NET busca `http://schemas.microsoft.com/ws/2008/06/identity/claims/role` y el token tiene simplemente `role` (o al revés).
   - *Comportamiento:* normalmente provoca `403` (deniega incluso al admin), pero una política mal definida (p. ej. `RequireAssertion(c => true)` por error) podría dejar pasar.
   - *Solución:* `JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();` al inicio de `Program.cs`.
3. **Reinicio de la API.**
   - *Síntoma:* se añadió `.RequireAuthorization("AdminOnly")` pero la app seguía con la versión anterior.
   - *Solución:* reiniciar siempre (`Ctrl+C` → `dotnet run`) tras cambiar configuración de seguridad.

### Checklist del cuadernillo

1. [ ] **Admin test:** login admin → Token A; `DELETE /orders/1` con Token A → `200 OK`.
2. [ ] **User test:** login user → Token B; `DELETE /orders/1` con Token B → `403 Forbidden`.
3. [ ] **Anonymous test:** sin cabecera `Authorization` → `401 Unauthorized`.

---

## 12.3 Gestión de secretos y defensa en profundidad

**Duración:** 15 min | **Nivel:** Intermedio

**Objetivo:** "higiene" de seguridad: separar la **configuración** (puertos, URLs) de los **secretos** (contraseñas, claves) y aplicar defensas pasivas mediante cabeceras HTTP.

### Parte 1: Gestión de secretos (User Secrets)

> **Nunca, bajo ninguna circunstancia, se suben contraseñas a un repositorio Git, aunque sea privado.**

**El problema:**

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=...;User Id=sa;Password=Aa123456;..." // MAL
},
"Jwt": {
  "Key": "ClaveSuperSecretaParaDesarrollo_123456!" // MAL
}
```

**La solución: Secret Manager.** Herramienta de desarrollo de .NET que guarda un JSON en la carpeta de perfil del usuario (`%APPDATA%` en Windows, `~/.microsoft` en Linux/Mac), **fuera del proyecto**.

1. **Inicializar:** `dotnet user-secrets init` (añade un ID único al `.csproj`).
2. **Guardar:** `dotnet user-secrets set "Jwt:Key" "ValorSeguro"`.
3. **Leer:** no hay que cambiar código; `builder.Configuration` combina automáticamente `appsettings.json` + UserSecrets + Variables de Entorno.

### Parte 2: Cabeceras de seguridad (análisis de ataques)

**1. MIME Sniffing (confusión de tipos)**
- *Ataque:* se permite subir imágenes; un atacante sube `script.jpg` con JavaScript malicioso. Si el navegador "se hace el listo" y analiza el contenido, podría ejecutarlo aunque el servidor dijo que era una imagen.
- *Defensa:* `X-Content-Type-Options: nosniff`. El navegador confía en el `Content-Type` enviado y no intenta adivinar.

**2. Clickjacking (secuestro de clics)**
- *Ataque:* una web trampa con un botón "¡GANASTE UN IPHONE!" y, encima, un `<iframe>` invisible que carga la página "Borrar cuenta" de tu aplicación. El usuario cree pulsar el premio y pulsa tu botón.
- *Defensa:* `X-Frame-Options: DENY` (o `SAMEORIGIN`). Prohíbe cargar tu web en un `<iframe>`.

**3. XSS reflejado**
- *Ataque:* un enlace como `mitienda.com/search?q=<script>robarCookies()</script>`. Si la web imprime la búsqueda tal cual, el navegador ejecuta el código y el atacante roba la sesión.
- *Defensa:* `X-XSS-Protection: 1; mode=block`. Activa filtros básicos en navegadores antiguos (IE, Chrome viejo) que bloquean la carga si el código ejecutable viene directamente de la URL.
- *Nota:* en seguridad moderna se complementa con **CSP (Content Security Policy)**.

### Laboratorio: implementación

Archivo: `Program.cs` (al principio del pipeline)

```csharp
app.Use(async (context, next) =>
{
    // Bloquea MIME Sniffing
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");

    // Bloquea Clickjacking
    context.Response.Headers.Append("X-Frame-Options", "DENY");

    // Filtro XSS básico
    context.Response.Headers.Append("X-XSS-Protection", "1; mode=block");

    await next();
});
```

### Checklist del cuadernillo (`docs/security-checklist.md`)

1. [ ] **Limpieza:** `appsettings.json` está vacío de claves reales.
2. [ ] **Secretos:** en producción (Azure/AWS) las claves están en Variables de Entorno o Key Vault.
3. [ ] **HTTPS:** el sitio redirige siempre a HTTPS (`app.UseHttpsRedirection`).
4. [ ] **Headers:** las cabeceras `X-` aparecen en las respuestas de la API.
5. [ ] **NuGet:** se ha ejecutado `dotnet list package --vulnerable` para detectar librerías con fallos conocidos.

---

# CIERRE

## Notas de coherencia entre manual y cuadernillos

Los cuadernillos son prácticas simplificadas; conviene tener presentes estas diferencias con las recomendaciones del manual:

| Aspecto | Cuadernillos (práctica) | Manual (recomendado en producción) |
|---|---|---|
| Emisión de tokens | La propia API emite los JWT en `/login` con usuario/contraseña fijos (`admin`/`password`) | **IdP centralizado** (Entra ID, Keycloak, Duende…); los servicios solo validan, nunca emiten ni conocen credenciales |
| Firma | Clave **simétrica** (HS256) compartida, guardada en `appsettings.json` | **Asimétrica (RS256)**; validación con `Authority` y JWKS (`.well-known/openid-configuration`) |
| Secretos | `Jwt:Key` en `appsettings.json` (12.1); luego se corrige con User Secrets (12.3) | User Secrets solo en desarrollo; en producción **bóveda** (Key Vault) con identidad administrada y rotación. Las variables de entorno se consideran una mejora parcial, con riesgos |
| Mapeo de claims | `JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear()` | `options.MapInboundClaims = false` con `RoleClaimType = "role"` / `NameClaimType = "sub"` en `TokenValidationParameters` |
| Scopes | `RequireClaim("scope", "orders.read")`: solo funciona si el IdP emite **un claim por scope** | Helper `HasScope` que cubre `scope` y `scp` y separa por espacios; evita falsos positivos y depende menos del IdP |
| Claims del token (12.1) | `ClaimTypes.Name` y `"Id"` | `sub` como identificador estándar (se reutiliza en `OrderOwnerHandler` y en el *rate limiter*) |
| Audiencia y tolerancia de reloj | `ValidAudience` fija; `ClockSkew` por defecto (5 min) | `Audience` configurada por API y `ClockSkew` de 30-60 s |
| Autorización de recursos | Roles y scopes por endpoint | Además, **autorización por recurso** (BOLA/IDOR) con handlers; `FallbackPolicy` para no dejar endpoints sin proteger |
| Cabeceras de seguridad | `X-Content-Type-Options`, `X-Frame-Options`, `X-XSS-Protection` | `X-XSS-Protection` es heredada (solo navegadores antiguos); el cuadernillo ya indica que se complementa con **CSP**. CORS restrictivo (7.4) y `UseHttpsRedirection` |
| Tráfico entre servicios | El cuadernillo propaga `X-Correlation-Id` (tema 11) | Servicio a servicio: **Client Credentials** o **mTLS**; Zero Trust exige revalidar en cada microservicio |
| Orden de middlewares | `UseAuthentication` → `UseAuthorization` → (CorrelationId) | Igual, más `UseCors` antes de la autenticación y `UseRateLimiter` después de la autorización |
