using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.Certificate;

public static class InternalCallerAuthExtensions {
    private static readonly string[] AllowedCallers = ["ClaimsService", "BackofficeService"];

    public static IServiceCollection AddInternalCallerAuth(this IServiceCollection services, string caCertificatePath) {
        var ca = X509CertificateLoader.LoadCertificateFromFile(caCertificatePath);

        services.AddAuthentication(CertificateAuthenticationDefaults.AuthenticationScheme)
            .AddCertificate(o => {
                o.AllowedCertificateTypes = CertificateTypes.Chained;
                o.ChainTrustValidationMode = X509ChainTrustMode.CustomRootTrust;
                o.CustomTrustStore.Add(ca);
                o.RevocationMode = X509RevocationMode.Online;
                o.ValidateCertificateUse = true;
                o.ValidateValidityPeriod = true;
                o.Events = new CertificateAuthenticationEvents {
                    OnCertificateValidated = ctx => {
                        var cn = ctx.ClientCertificate.GetNameInfo(X509NameType.SimpleName, false);
                        ctx.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                            [new Claim(ClaimTypes.Name, cn, ClaimValueTypes.String, ctx.Options.ClaimsIssuer)],
                            ctx.Scheme.Name));
                        ctx.Success();
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorizationBuilder().AddPolicy("InternalCallers", p => p
            .AddAuthenticationSchemes(CertificateAuthenticationDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(c => c.User.Identity?.Name is { } n && AllowedCallers.Contains(n)));

        return services;
    }
}
