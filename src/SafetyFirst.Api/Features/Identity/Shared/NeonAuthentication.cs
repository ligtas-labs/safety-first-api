using System.Security.Claims;
using System.Text.Json;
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
            var resource = config["AndroidOAuth:Resource"];
            var clientId = config["AndroidOAuth:ClientId"];
            var nativeEnabled = !string.IsNullOrWhiteSpace(resource) && !string.IsNullOrWhiteSpace(clientId);
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
            {
                var principal = context.Principal!;
                var issuer = context.SecurityToken.Issuer;
                var audience = principal.FindAll("aud").Select(c => c.Value).ToArray();
                if (issuer == origin && audience.Contains(origin)) return;
                if (!nativeEnabled || issuer != address.TrimEnd('/') || !audience.Contains(resource)
                    || principal.FindFirst("client_id")?.Value != clientId)
                {
                    context.Fail("Incorrect token audience or client.");
                    return;
                }
                var token = context.Request.Headers.Authorization.ToString();
                using var request = new HttpRequestMessage(HttpMethod.Get, address.TrimEnd('/') + "/oauth2/userinfo");
                request.Headers.Authorization = System.Net.Http.Headers.AuthenticationHeaderValue.Parse(token);
                using var http = context.HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("neon-userinfo");
                using var response = await http.SendAsync(request, context.HttpContext.RequestAborted);
                if (!response.IsSuccessStatusCode) { context.Fail("User identity unavailable."); return; }
                using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(context.HttpContext.RequestAborted));
                var user = json.RootElement;
                if (!user.TryGetProperty("sub", out var sub) || sub.GetString() != principal.FindFirst("sub")?.Value
                    || !user.TryGetProperty("email_verified", out var verified) || verified.ValueKind != JsonValueKind.True
                    || !user.TryGetProperty("email", out var email) || string.IsNullOrWhiteSpace(email.GetString()))
                { context.Fail("A verified email is required."); return; }
                var identity = (ClaimsIdentity)principal.Identity!;
                foreach (var claim in identity.Claims.Where(c => c.Type is "email" or "emailVerified").ToList())
                    identity.RemoveClaim(claim);
                identity.AddClaim(new Claim("email", email.GetString()!));
                identity.AddClaim(new Claim("emailVerified", "true"));
            }
            };
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuers = nativeEnabled ? [origin, address.TrimEnd('/')] : [origin],
                ValidAudiences = nativeEnabled ? [origin, resource!] : [origin],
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
