# Protección de la API de reservas de salas de Tarvenia: resolución

## Tarea 1. `AddJwtBearer`

```csharp
.AddJwtBearer(options =>
{
    options.Authority = "https://idp.tarvenia.test/realms/tarvenia";
    options.Audience = "bookings-api";
    options.MapInboundClaims = false;          // conserva "sub", "role", "scope"
    options.TokenValidationParameters = new TokenValidationParameters
    {
        NameClaimType = "sub",
        RoleClaimType = "role",
        ClockSkew = TimeSpan.FromSeconds(30)
    };
});
```

## Tarea 2. Método de extensión `HasScope` y política `BookingsWrite`

Método de extensión (declarado tras las sentencias de nivel superior):

```csharp
public static class ClaimsPrincipalExtensions
{
    public static bool HasScope(this ClaimsPrincipal user, string scope) =>
        user.FindAll(c => c.Type is "scope" or "scp")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(scope);
}
```

Política, en el lugar de `// Tarea 2` dentro de `AddAuthorization`:

```csharp
options.AddPolicy("BookingsWrite", p => p
    .RequireAuthenticatedUser()
    .RequireAssertion(ctx => ctx.User.HasScope("bookings.write")));
```

## Tarea 3. `BookingOwnerHandler`

```csharp
public class BookingOwnerHandler : AuthorizationHandler<BookingOwnerRequirement, Booking>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, BookingOwnerRequirement requirement, Booking resource)
    {
        if (context.User.FindFirstValue("sub") == resource.OwnerId
            || context.User.IsInRole("FacilityManager"))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
```

## Tarea 4. Endpoint `DELETE /bookings/{id}`

```csharp
app.MapDelete("/bookings/{id:int}", async (
    int id, ClaimsPrincipal user, IBookingStore store, IAuthorizationService auth) =>
{
    var booking = await store.FindAsync(id);
    if (booking is null) return Results.NotFound();

    var result = await auth.AuthorizeAsync(user, booking, "BookingOwner");
    if (!result.Succeeded) return Results.NotFound();   // no revela que existe

    await store.DeleteAsync(id);
    return Results.NoContent();
}).RequireAuthorization();   // sin token: 401
```

## Comprobación con los casos de prueba

| Petición                     | Resultado | Por qué                                                                      |
| ---------------------------- | --------- | ---------------------------------------------------------------------------- |
| POST /bookings con A         | 201       | `scope` incluye `bookings.write`.                                            |
| POST /bookings con B         | 403       | Autenticado, pero sin `bookings.write`.                                      |
| DELETE /bookings/7 con C     | 404       | `u-300` no es el dueño (`u-100`) ni `FacilityManager`.                       |
| DELETE /bookings/7 con B     | 204       | Rol `FacilityManager`.                                                       |
| DELETE /bookings/99 con A    | 404       | La reserva no existe.                                                        |
| Cualquier petición sin token | 401       | `RequireAuthorization()` (y la `FallbackPolicy` para el resto de endpoints). |
