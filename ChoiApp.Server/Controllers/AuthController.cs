using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private const string OAuthCookie = "choi_oauth_state";
    private const string OAuthCookiePath = "/api/auth/oauth";
    private const string ExchangePrefix = "choi_oauth_exchange:";
    private static readonly TimeSpan ExchangeLifetime = TimeSpan.FromMinutes(2);

    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly AuditService _audit;
    private readonly IMemoryCache _cache;
    private readonly OAuthService _oauth;
    private readonly IDataProtector _oauthProtector;

    public AuthController(AppDbContext db, TokenService tokens, AuditService audit, IMemoryCache cache,
        OAuthService oauth, IDataProtectionProvider protection)
    {
        _db = db; _tokens = tokens; _audit = audit; _cache = cache; _oauth = oauth;
        _oauthProtector = protection.CreateProtector("ChoiApp.OAuth.State.v1");
    }

    public record LoginRequest(string? Username, string? Password);

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        var username = (req.Username ?? "").Trim();
        if (username.Length == 0 || string.IsNullOrEmpty(req.Password))
            return BadRequest(new { error = "Enter your username and password." });

        var user = await _db.Users
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Username == username);
        if (user == null || !user.IsActive || !PasswordHasher.Verify(req.Password, user.PasswordHash, user.PasswordSalt))
        {
            await _audit.WriteAsync(user?.Id, "auth.login.failed", "User", user?.Id.ToString(), new { username });
            return Unauthorized(new { error = "Wrong username or password." });
        }

        var roles = user.UserRoles.Select(ur => ur.Role!.RoleCode).ToList();
        var perms = roles.SelectMany(DbSeeder.PermissionsFor).Distinct().ToList();
        user.LastLoginAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        var token = _tokens.CreateToken(user, roles, perms);
        await _audit.WriteAsync(user.Id, "auth.login", "User", user.Id.ToString(), null);

        return Ok(new
        {
            token,
            user = new { id = user.Id, username = user.Username, displayName = user.DisplayName, email = user.Email, roles },
            permissions = perms
        });
    }

    // ---- Sign up (new account) ----

    public record RegisterRequest(string? FullName, string? CompanyName, string? Email, string? Username, string? Password);

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        var fullName = (req.FullName ?? "").Trim();
        var company = (req.CompanyName ?? "").Trim();
        var email = (req.Email ?? "").Trim().ToLowerInvariant();
        var username = (req.Username ?? "").Trim();
        var password = req.Password ?? "";

        if (fullName.Length is < 2 or > 120)
            return BadRequest(new { error = "Enter your full name." });
        if (company.Length is < 2 or > 160)
            return BadRequest(new { error = "Enter your company name." });
        if (email.Length > 160 || !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            return BadRequest(new { error = "Enter a valid email address." });
        if (!Regex.IsMatch(username, @"^[A-Za-z0-9][A-Za-z0-9._-]{2,39}$"))
            return BadRequest(new { error = "Username must be 3 to 40 characters. Use letters, numbers, dots, dashes or underscores." });
        if (password.Length < 10)
            return BadRequest(new { error = "The password must have at least 10 characters." });
        if (password.Length > 128)
            return BadRequest(new { error = "The password must have 128 characters or fewer." });

        var usernameLower = username.ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Username.ToLower() == usernameLower))
            return Conflict(new { error = "That username is already taken." });
        if (await _db.Users.AnyAsync(u => u.Email != null && u.Email.ToLower() == email))
            return Conflict(new { error = "An account with this email already exists. Sign in instead." });

        var role = await _db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "CLIENT");
        if (role == null)
            return StatusCode(500, new { error = "Registration is not ready. The default role is missing." });

        var now = DateTime.UtcNow;
        var (hash, salt) = PasswordHasher.Hash(password);
        var user = new User
        {
            Username = username,
            DisplayName = fullName,
            Email = email,
            CompanyName = company,
            PasswordHash = hash,
            PasswordSalt = salt,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Users.Add(user);
        _db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, AssignedAt = now });
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return Conflict(new { error = "An account with these details already exists. Sign in instead." });
        }

        var roles = new List<string> { role.RoleCode };
        var perms = DbSeeder.PermissionsFor(role.RoleCode).Distinct().ToList();
        var token = _tokens.CreateToken(user, roles, perms);
        await _audit.WriteAsync(user.Id, "auth.register", "User", user.Id.ToString(), new { username = user.Username, company });

        return StatusCode(StatusCodes.Status201Created, new
        {
            token,
            user = new { id = user.Id, username = user.Username, displayName = user.DisplayName, email = user.Email, roles },
            permissions = perms
        });
    }

    // ---- OAuth 2.0 / OpenID Connect: Google and Microsoft ----

    [HttpGet("oauth/{provider}/start")]
    [AllowAnonymous]
    public IActionResult OAuthStart(string provider)
    {
        provider = (provider ?? "").Trim().ToLowerInvariant();
        if (!_oauth.IsSupported(provider)) return OAuthError("oauth_provider");
        if (!_oauth.IsConfigured(provider)) return OAuthError($"{provider}_not_configured");

        // Start on the configured callback host, so the state cookie and the callback share one host.
        var canonical = _oauth.CanonicalStartUrl(provider, Request.Scheme, Request.Host.Value ?? "localhost");
        if (canonical != null) return Redirect(canonical);

        var redirectUri = _oauth.BuildRedirectUri(provider, Request.Scheme, Request.Host.Value ?? "localhost");
        var (url, payload) = _oauth.BuildAuthorizeRequest(provider, redirectUri);
        var protectedPayload = _oauthProtector.Protect(JsonSerializer.Serialize(payload));
        Response.Cookies.Append(OAuthCookie, protectedPayload, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = OAuthCookiePath,
            MaxAge = TimeSpan.FromMinutes(10),
            IsEssential = true
        });
        return Redirect(url);
    }

    [HttpGet("oauth/{provider}/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> OAuthCallback(string provider, [FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        provider = (provider ?? "").Trim().ToLowerInvariant();
        Response.Cookies.Delete(OAuthCookie, new CookieOptions { Path = OAuthCookiePath });
        if (!_oauth.IsSupported(provider)) return OAuthError("oauth_provider");
        if (!string.IsNullOrEmpty(error))
            return OAuthError(error == "access_denied" ? "oauth_cancelled" : "oauth_failed");
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            return OAuthError("oauth_failed");

        if (!Request.Cookies.TryGetValue(OAuthCookie, out var raw) || string.IsNullOrWhiteSpace(raw))
            return OAuthError("oauth_state");

        OAuthStatePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<OAuthStatePayload>(_oauthProtector.Unprotect(raw));
        }
        catch (Exception)
        {
            payload = null;
        }
        if (payload == null
            || payload.Provider != provider
            || !FixedEquals(payload.State, state)
            || payload.ExpiresAt < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return OAuthError("oauth_state");

        OAuthIdentity identity;
        try
        {
            identity = await _oauth.CompleteAsync(provider, code, payload);
        }
        catch (OAuthException ex)
        {
            return OAuthError(ex.Code);
        }
        catch (Exception)
        {
            return OAuthError("oauth_failed");
        }

        try
        {
            var (user, _) = await ResolveOAuthUserAsync(identity);
            var full = await _db.Users
                .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(u => u.Id == user.Id);
            if (full == null || !full.IsActive) return OAuthError("oauth_account_disabled");

            full.LastLoginAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var roles = full.UserRoles.Select(ur => ur.Role!.RoleCode).ToList();
            var perms = roles.SelectMany(DbSeeder.PermissionsFor).Distinct().ToList();
            var token = _tokens.CreateToken(full, roles, perms);
            var grant = new
            {
                token,
                user = new { id = full.Id, username = full.Username, displayName = full.DisplayName, email = full.Email, roles },
                permissions = perms
            };
            var exchangeCode = Base64Url(RandomNumberGenerator.GetBytes(32));
            _cache.Set(ExchangePrefix + exchangeCode, grant, ExchangeLifetime);
            return Redirect("/?oauth_code=" + Uri.EscapeDataString(exchangeCode));
        }
        catch (OAuthException ex)
        {
            return OAuthError(ex.Code);
        }
        catch (Exception)
        {
            return OAuthError("oauth_failed");
        }
    }

    public record OAuthExchangeRequest(string? Code);

    [HttpPost("oauth/exchange")]
    [AllowAnonymous]
    public IActionResult OAuthExchange([FromBody] OAuthExchangeRequest req)
    {
        var code = (req.Code ?? "").Trim();
        if (code.Length == 0)
            return BadRequest(new { error = "The sign-in code is missing." });
        var key = ExchangePrefix + code;
        if (!_cache.TryGetValue(key, out object? grant) || grant == null)
            return BadRequest(new { error = "This sign-in link expired. Try again." });
        _cache.Remove(key);
        return Ok(grant);
    }

    private async Task<(User User, bool Created)> ResolveOAuthUserAsync(OAuthIdentity id)
    {
        var now = DateTime.UtcNow;

        var existingLogin = await _db.ExternalLogins
            .Include(x => x.User).ThenInclude(u => u!.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(x => x.Provider == id.Provider && x.ProviderKey == id.ProviderKey);
        if (existingLogin?.User != null)
        {
            var linkedUser = existingLogin.User;
            if (!linkedUser.IsActive) throw new OAuthException("oauth_account_disabled", "This account is disabled.");
            existingLogin.Email = id.Email;
            await _db.SaveChangesAsync();
            await _audit.WriteAsync(linkedUser.Id, "auth.oauth.login", "User", linkedUser.Id.ToString(), new { provider = id.Provider });
            return (linkedUser, false);
        }

        var email = id.Email.ToLowerInvariant();
        var byEmail = await _db.Users.Include(x => x.UserRoles).ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == email);
        if (byEmail != null)
        {
            if (!byEmail.IsActive) throw new OAuthException("oauth_account_disabled", "This account is disabled.");
            _db.ExternalLogins.Add(new ExternalLogin
            {
                Provider = id.Provider, ProviderKey = id.ProviderKey, UserId = byEmail.Id, Email = id.Email, CreatedAt = now
            });
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
                var raced = await _db.ExternalLogins.Include(x => x.User)
                    .FirstOrDefaultAsync(x => x.Provider == id.Provider && x.ProviderKey == id.ProviderKey);
                if (raced?.User == null) throw new OAuthException("oauth_failed", "The account could not be linked.");
                if (!raced.User.IsActive) throw new OAuthException("oauth_account_disabled", "This account is disabled.");
                return (raced.User, false);
            }
            await _audit.WriteAsync(byEmail.Id, "auth.oauth.linked", "User", byEmail.Id.ToString(), new { provider = id.Provider });
            return (byEmail, false);
        }

        // First social sign-in for this email: create one standard account.
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "CLIENT");
        if (role == null) throw new OAuthException("oauth_failed", "The default role is missing.");
        var username = await UniqueUsernameAsync(email);
        var (hash, salt) = PasswordHasher.Hash(Base64Url(RandomNumberGenerator.GetBytes(32)));
        var displayName = string.IsNullOrWhiteSpace(id.Name) ? email.Split('@')[0] : id.Name.Trim();
        if (displayName.Length > 120) displayName = displayName[..120];
        var created = new User
        {
            Username = username,
            DisplayName = displayName,
            Email = email,
            PasswordHash = hash,
            PasswordSalt = salt,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Users.Add(created);
        _db.UserRoles.Add(new UserRole { UserId = created.Id, RoleId = role.Id, AssignedAt = now });
        _db.ExternalLogins.Add(new ExternalLogin
        {
            Provider = id.Provider, ProviderKey = id.ProviderKey, UserId = created.Id, Email = email, CreatedAt = now
        });
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            var raced = await _db.ExternalLogins.Include(x => x.User)
                .FirstOrDefaultAsync(x => x.Provider == id.Provider && x.ProviderKey == id.ProviderKey);
            if (raced?.User != null)
            {
                if (!raced.User.IsActive) throw new OAuthException("oauth_account_disabled", "This account is disabled.");
                return (raced.User, false);
            }
            var racedEmail = await _db.Users.Include(x => x.UserRoles).ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == email);
            if (racedEmail == null) throw new OAuthException("oauth_failed", "The account could not be created.");
            if (!racedEmail.IsActive) throw new OAuthException("oauth_account_disabled", "This account is disabled.");
            _db.ExternalLogins.Add(new ExternalLogin
            {
                Provider = id.Provider, ProviderKey = id.ProviderKey, UserId = racedEmail.Id, Email = email, CreatedAt = now
            });
            try { await _db.SaveChangesAsync(); } catch (DbUpdateException) { _db.ChangeTracker.Clear(); }
            return (racedEmail, false);
        }
        await _audit.WriteAsync(created.Id, "auth.oauth.register", "User", created.Id.ToString(), new { provider = id.Provider });
        return (created, true);
    }

    private async Task<string> UniqueUsernameAsync(string email)
    {
        var local = email.Split('@')[0].ToLowerInvariant();
        var sb = new StringBuilder();
        foreach (var ch in local) sb.Append(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '.');
        var baseName = sb.ToString().Trim('.', '-', '_');
        if (baseName.Length < 3) baseName = "user" + baseName;
        if (baseName.Length > 32) baseName = baseName[..32];
        var candidate = baseName;
        for (var i = 1; i <= 50; i++)
        {
            var lower = candidate.ToLowerInvariant();
            if (!await _db.Users.AnyAsync(u => u.Username.ToLower() == lower)) return candidate;
            candidate = baseName + i;
        }
        return baseName + "-" + Base64Url(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
    }

    private IActionResult OAuthError(string code) => Redirect("/?oauth_error=" + Uri.EscapeDataString(code));

    private static bool FixedEquals(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ---- Session ----

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var id = User.UserId();
        if (id == null) return Unauthorized();
        var user = await _db.Users.Include(u => u.UserRoles).ThenInclude(ur => ur.Role).FirstOrDefaultAsync(u => u.Id == id);
        if (user == null || !user.IsActive) return Unauthorized();
        var roles = user.UserRoles.Select(ur => ur.Role!.RoleCode).ToList();
        return Ok(new
        {
            user = new { id = user.Id, username = user.Username, displayName = user.DisplayName, email = user.Email, roles, lastLoginAt = user.LastLoginAt },
            permissions = roles.SelectMany(DbSeeder.PermissionsFor).Distinct().ToList()
        });
    }

    public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        var id = User.UserId();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return Unauthorized();
        if (!PasswordHasher.Verify(req.CurrentPassword ?? "", user.PasswordHash, user.PasswordSalt))
            return BadRequest(new { error = "The current password is wrong." });
        if (string.IsNullOrEmpty(req.NewPassword) || req.NewPassword.Length < 10)
            return BadRequest(new { error = "The new password must have at least 10 characters." });
        var (hash, salt) = PasswordHasher.Hash(req.NewPassword);
        user.PasswordHash = hash; user.PasswordSalt = salt; user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(user.Id, "auth.password.changed", "User", user.Id.ToString(), null);
        return Ok(new { ok = true });
    }
}
