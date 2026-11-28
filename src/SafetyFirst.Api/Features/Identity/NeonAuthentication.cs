using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ScottBrady.IdentityModel.Tokens;

namespace SafetyFirst.Api.Features.Identity;

internal static class NeonAuthentication
{
    public static void AddNeonAuthentication(this IServiceCollection services, IConfiguration config)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            var address = config["NEON_AUTH_BASE_URL"];
            if (string.IsNullOrWhiteSpace(address)) return;
            var endpoint = new Uri(address, UriKind.Absolute);
            if (endpoint.Scheme != "https") throw new InvalidOperationException("Neon Auth requires HTTPS.");
            var origin = endpoint.GetLeftPart(UriPartial.Authority);
            options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                address.TrimEnd('/') + "/.well-known/jwks.json", new NeonKeys(),
                new HttpDocumentRetriever { RequireHttps = true });
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = origin,
                ValidAudience = origin,
                ValidAlgorithms = ["EdDSA"],
                ValidateIssuerSigningKey = true,
                ClockSkew = TimeSpan.FromSeconds(15)
            };
        });
        services.AddAuthorization();
    }

    private sealed class NeonKeys : IConfigurationRetriever<OpenIdConnectConfiguration>
    {
        public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address,
            IDocumentRetriever retriever, CancellationToken cancel)
        {
            var document = await retriever.GetDocumentAsync(address, cancel);
            var result = new OpenIdConnectConfiguration();
            foreach (var key in new JsonWebKeySet(document).Keys.Where(k =>
                k.Kty == "OKP" && k.Crv == "Ed25519" && k.Alg == "EdDSA" && !string.IsNullOrEmpty(k.Kid)))
            {
                var parameters = new EdDsaParameters("Ed25519") { X = Base64UrlEncoder.DecodeBytes(key.X) };
                result.SigningKeys.Add(new EdDsaSecurityKey(EdDsa.Create(parameters)) { KeyId = key.Kid });
            }
            return result;
        }
    }
}
