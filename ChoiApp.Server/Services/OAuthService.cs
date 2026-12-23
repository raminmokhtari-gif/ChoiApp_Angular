using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace ChoiApp.Server.Services;

public class OAuthProviderOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string TenantId { get; set; } = "common";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public class OAuthOptions
{
    public OAuthProviderOptions Google { get; set; } = new();
    public OAuthProviderOptions Microsoft { get; set; } = new();
    public string RedirectBaseUrl { get; set; } = "";
}

public class OAuthStatePayload
{
    public string State { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string Verifier { get; set; } = "";
    public string Provider { get; set; } = "";
    public string RedirectUri { get; set; } = "";
    public long ExpiresAt { get; set; }
}

public class OAuthIdentity
{
    public string Provider { get; set; } = "";
    public string ProviderKey { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
}

public class OAuthException : Exception
{
    public string Code { get; }
    public OAuthException(string code, string message) : base(message) { Code = code; }
}

/// <summary>
/// Server-side OAuth 2.0 authorization code flow with OpenID Connect for Google and Microsoft.
/// Client secrets stay on the server. State, nonce and PKCE protect the redirect and code exchange.
/// </summary>
public class OAuthService
{
    private readonly OAuthOptions _opt;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _managers = new();

    public OAuthService(OAuthOptions opt, IHttpClientFactory httpFactory)
    {
        _opt = opt;
        _httpFactory = httpFactory;
    }

    public bool IsSupported(string provider) => provider is "google" or "microsoft";

    public bool IsConfigured(string provider) => IsSupported(provider) && ProviderOptions(provider).IsConfigured;

    public string BuildRedirectUri(string provider, string scheme, string host)
    {
        var baseUrl = (_opt.RedirectBaseUrl ?? "").Trim().TrimEnd('/');
        if (baseUrl.Length == 0) baseUrl = $"{scheme}://{host}";
        return $"{baseUrl}/api/auth/oauth/{provider}/callback";
    }

    /// <summary>
    /// When a callback base URL is configured, the OAuth start must run on that host.
    /// This keeps the state cookie and the callback on the same address, for example
    /// localhost when the app is opened at 127.0.0.1 (Microsoft requires http://localhost or https).
    /// Returns the URL to move to, or null when the request is already on the base host.
    /// </summary>
    public string? CanonicalStartUrl(string provider, string scheme, string host)
    {
        var baseUrl = (_opt.RedirectBaseUrl ?? "").Trim().TrimEnd('/');
        if (baseUrl.Length == 0) return null;
        var current = $"{scheme}://{host}".TrimEnd('/');
        if (string.Equals(current, baseUrl, StringComparison.OrdinalIgnoreCase)) return null;
        return $"{baseUrl}/api/auth/oauth/{provider}/start";
    }

    public (string Url, OAuthStatePayload State) BuildAuthorizeRequest(string provider, string redirectUri)
    {
        var o = ProviderOptions(provider);
        var meta = Metadata(provider, o);
        var state = RandomToken(32);
        var nonce = RandomToken(24);
        var verifier = RandomToken(48);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var query = new Dictionary<string, string>
        {
            ["client_id"] = o.ClientId.Trim(),
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["response_mode"] = "query",
            ["scope"] = meta.Scope,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account"
        };
        if (provider == "google") query["access_type"] = "online";

        var url = meta.Authorize + "?" + string.Join("&",
            query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

        return (url, new OAuthStatePayload
        {
            State = state,
            Nonce = nonce,
            Verifier = verifier,
            Provider = provider,
            RedirectUri = redirectUri,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()
        });
    }

    public async Task<OAuthIdentity> CompleteAsync(string provider, string code, OAuthStatePayload state)
    {
        var o = ProviderOptions(provider);
        var meta = Metadata(provider, o);
        var http = _httpFactory.CreateClient("oauth");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = state.RedirectUri,
            ["client_id"] = o.ClientId.Trim(),
            ["client_secret"] = o.ClientSecret.Trim(),
            ["code_verifier"] = state.Verifier
        });

        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsync(meta.Token, content);
        }
        catch (Exception)
        {
            throw new OAuthException("oauth_failed", "The sign-in provider could not be reached.");
        }

        using (resp)
        {
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                throw new OAuthException("oauth_failed", "The sign-in provider rejected the request.");

            string? idToken = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("id_token", out var t)) idToken = t.GetString();
            }
            catch (JsonException) { }
            if (string.IsNullOrWhiteSpace(idToken))
                throw new OAuthException("oauth_failed", "The sign-in provider did not return an identity token.");

            var config = await GetConfigurationAsync(provider, o, meta);
            var handler = new JsonWebTokenHandler { MapInboundClaims = false };
            var parameters = new TokenValidationParameters
            {
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = config.SigningKeys,
                ValidateAudience = true,
                ValidAudience = o.ClientId.Trim(),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1),
                ValidateIssuer = provider == "google",
                ValidIssuers = provider == "google"
                    ? new[] { "https://accounts.google.com", "accounts.google.com" }
                    : null
            };

            TokenValidationResult result;
            try
            {
                result = await handler.ValidateTokenAsync(idToken, parameters);
            }
            catch (Exception)
            {
                throw new OAuthException("oauth_failed", "The identity token could not be verified.");
            }
            if (!result.IsValid)
                throw new OAuthException("oauth_failed", "The identity token could not be verified.");

            var claims = result.ClaimsIdentity.Claims
                .GroupBy(c => c.Type)
                .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

            // Bind the token to this sign-in attempt.
            if (!claims.TryGetValue("nonce", out var nonce) || !FixedEquals(nonce, state.Nonce))
                throw new OAuthException("oauth_state", "The sign-in response could not be verified.");

            if (provider == "microsoft") ValidateMicrosoftIssuer(claims, TenantId(o));

            var email = claims.TryGetValue("email", out var e) ? (e ?? "").Trim() : "";
            if (email.Length == 0 && provider == "microsoft" && claims.TryGetValue("preferred_username", out var upn))
                email = (upn ?? "").Trim();
            email = email.ToLowerInvariant();

            if (provider == "google")
            {
                var verified = claims.TryGetValue("email_verified", out var ev)
                    && string.Equals((ev ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase);
                if (!verified)
                    throw new OAuthException("oauth_email_unverified", "The email address is not verified with Google.");
            }
            if (email.Length == 0 || !email.Contains('@'))
                throw new OAuthException("oauth_email_missing", "The sign-in provider did not share an email address.");

            var key = claims.TryGetValue("sub", out var sub) ? (sub ?? "").Trim() : "";
            if (key.Length == 0 && claims.TryGetValue("oid", out var oid)) key = (oid ?? "").Trim();
            if (key.Length == 0)
                throw new OAuthException("oauth_failed", "The sign-in provider did not return an account identifier.");

            var name = claims.TryGetValue("name", out var n) ? (n ?? "").Trim() : "";
            return new OAuthIdentity { Provider = provider, ProviderKey = key, Email = email, Name = name };
        }
    }

    private static void ValidateMicrosoftIssuer(Dictionary<string, string> claims, string tenant)
    {
        claims.TryGetValue("iss", out var iss);
        claims.TryGetValue("tid", out var tid);
        iss ??= ""; tid ??= "";
        const string prefix = "https://login.microsoftonline.com/";
        const string suffix = "/v2.0";
        if (!iss.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !iss.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            throw new OAuthException("oauth_failed", "The identity token issuer is not valid.");
        var issuerTenant = iss[prefix.Length..^suffix.Length].Trim('/');
        if (tid.Length == 0 || !string.Equals(issuerTenant, tid, StringComparison.OrdinalIgnoreCase))
            throw new OAuthException("oauth_failed", "The identity token tenant is not valid.");
        var allowed = tenant is "" or "common" or "organizations" or "consumers";
        if (!allowed && !string.Equals(tenant, issuerTenant, StringComparison.OrdinalIgnoreCase))
            throw new OAuthException("oauth_failed", "The identity token issuer is not valid.");
    }

    private async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string provider, OAuthProviderOptions o, ProviderMetadata meta)
    {
        var tenant = provider == "microsoft" ? TenantId(o) : "";
        var manager = _managers.GetOrAdd(provider + ":" + tenant, _ =>
        {
            var retriever = new HttpDocumentRetriever(_httpFactory.CreateClient("oauth")) { RequireHttps = true };
            return new ConfigurationManager<OpenIdConnectConfiguration>(meta.Metadata, new OpenIdConnectConfigurationRetriever(), retriever);
        });
        try
        {
            return await manager.GetConfigurationAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            throw new OAuthException("oauth_failed", "The sign-in provider configuration could not be loaded.");
        }
    }

    private OAuthProviderOptions ProviderOptions(string provider) => provider switch
    {
        "google" => _opt.Google,
        "microsoft" => _opt.Microsoft,
        _ => throw new OAuthException("oauth_provider", "This sign-in provider is not supported.")
    };

    private static string TenantId(OAuthProviderOptions o)
    {
        var tenant = (o.TenantId ?? "").Trim();
        // Keep the tenant id safe to put in a URL path.
        if (tenant.Length == 0) return "common";
        foreach (var ch in tenant)
            if (!(char.IsLetterOrDigit(ch) || ch is '.' or '-')) return "common";
        return tenant;
    }

    private static ProviderMetadata Metadata(string provider, OAuthProviderOptions o)
    {
        if (provider == "google")
        {
            return new ProviderMetadata(
                "https://accounts.google.com/o/oauth2/v2/auth",
                "https://oauth2.googleapis.com/token",
                "https://accounts.google.com/.well-known/openid-configuration",
                "openid email profile");
        }
        var tenant = TenantId(o);
        var root = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0";
        return new ProviderMetadata(
            root + "/authorize",
            root + "/token",
            $"https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration",
            "openid profile email");
    }

    private static bool FixedEquals(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }

    private static string RandomToken(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private record ProviderMetadata(string Authorize, string Token, string Metadata, string Scope);
}
