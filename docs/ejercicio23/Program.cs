using System.Threading.RateLimiting;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(h => h.ClientCertificateMode = ClientCertificateMode.RequireCertificate));

if (builder.Environment.IsProduction())
    builder.Configuration.AddAzureKeyVault(
        new Uri("https://salvenia-refunds.vault.azure.net/"),
        new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned),
        new AzureKeyVaultConfigurationOptions { ReloadInterval = TimeSpan.FromMinutes(10) });

builder.Services.AddOptions<RefundOptions>().BindConfiguration("Refunds");

builder.Services.AddInternalCallerAuth(
    Path.Combine(builder.Environment.ContentRootPath, "certs", "salvenia-internal-ca.crt"));

builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("PerCaller", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.Identity?.Name ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

var app = builder.Build();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapPost("/internal/refunds", (RefundRequest req, IOptionsMonitor<RefundOptions> options) => {
    var cfg = options.CurrentValue;
    if (string.IsNullOrWhiteSpace(cfg.GatewayApiKey))
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    if (req.Amount <= 0 || req.Amount > cfg.MaxAmount)
        return Results.BadRequest(new { error = "Importe fuera de rango." });
    return Results.Accepted(value: new { req.RefundId });
})
.RequireAuthorization("InternalCallers")
.RequireRateLimiting("PerCaller");

app.Run();
public record RefundRequest(Guid RefundId, decimal Amount);

public class RefundOptions {
    public string? GatewayApiKey { get; set; }
    public decimal MaxAmount { get; set; }
}
