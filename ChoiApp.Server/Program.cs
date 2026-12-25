using System.Text;
using System.Text.Json;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Railway (and other PaaS) provide the listening port via the PORT environment variable.
// Bind to 0.0.0.0 so the platform's router can reach the process.
var portEnv = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(portEnv) && int.TryParse(portEnv, out var portNum))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{portNum}");
}

var conn = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not set.");
// Normalize common typo where "User ID=" is entered without a space ("UserID=").
conn = System.Text.RegularExpressions.Regex.Replace(conn, @"(?i)(^|;)\s*UserID\s*=", "$1User ID=");
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(conn, sql =>
    sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(15), errorNumbersToAdd: null)));

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Key))
{
    if (builder.Environment.IsDevelopment())
    {
        jwt.Key = "dev-only-choi-jwt-signing-key-change-me-please-0123456789";
    }
    else
    {
        // Generate an ephemeral key so PaaS deployments (e.g. Railway) do not crash-loop before Jwt__Key is configured.
        jwt.Key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
        Console.Error.WriteLine("WARNING: Jwt:Key is not set. Using an ephemeral signing key; set Jwt__Key (>= 32 chars) in environment variables for persistent sessions.");
    }
}
if (jwt.Key.Length < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");

builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Ai:Qwen").Get<QwenOptions>() ?? new QwenOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection("Voice").Get<VoiceOptions>() ?? new VoiceOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection("OAuth").Get<OAuthOptions>() ?? new OAuthOptions());
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("oauth", c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<OAuthService>();
var bootOpts = builder.Configuration.GetSection("Bootstrap").Get<BootstrapOptions>() ?? new BootstrapOptions();
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_USER"))) bootOpts.OwnerUsername = Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_USER")!;
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_PASSWORD"))) bootOpts.OwnerPassword = Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_PASSWORD")!;
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_CLIENT_USER"))) bootOpts.ClientUsername = Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_CLIENT_USER")!;
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_CLIENT_PASSWORD"))) bootOpts.ClientPassword = Environment.GetEnvironmentVariable("CHOI_BOOTSTRAP_CLIENT_PASSWORD")!;
builder.Services.AddSingleton(bootOpts);
builder.Services.AddHttpClient("qwen");
builder.Services.AddHttpClient("voice");
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<QwenClient>();
builder.Services.AddScoped<VoiceService>();
builder.Services.AddScoped<WorkflowEngine>();
builder.Services.AddScoped<AssistantService>();
builder.Services.AddScoped<ToolRegistryService>();
builder.Services.AddHostedService<BackgroundAutomationService>();

builder.Services.AddCors(o => o.AddPolicy("ChoiCors", p =>
    p.WithOrigins(
        "https://choiappangular-production.up.railway.app",
        "http://localhost:4200",
        "https://localhost:4200",
        "http://127.0.0.1:4200",
        "https://127.0.0.1:4200")
     .AllowAnyMethod()
     .AllowAnyHeader()
     .AllowCredentials()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer,
        ValidateAudience = true, ValidAudience = jwt.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1)
    };
});
builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DictionaryKeyPolicy = null;
});

var app = builder.Build();

// Error middleware: map known errors, log unexpected errors to ErrorLogs.
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (WorkflowException ex)
    {
        ctx.Response.StatusCode = ex.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (QwenUnavailableException ex)
    {
        ctx.Response.StatusCode = 503;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message, code = "QWEN_UNAVAILABLE" });
    }
    catch (VoiceNotConfiguredException ex)
    {
        ctx.Response.StatusCode = 503;
        await ctx.Response.WriteAsJsonAsync(new { error = ex.Message, code = "VOICE_NOT_CONFIGURED" });
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
        try
        {
            using var scope = ctx.RequestServices.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ErrorLogs.Add(new ErrorLog
            {
                UserId = ctx.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is string s && Guid.TryParse(s, out var uid) ? uid : null,
                Source = "Server",
                Message = ex.Message,
                StackTrace = ex.ToString(),
                Path = ctx.Request.Path,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        catch { }
        if (!ctx.Response.HasStarted)
        {
            ctx.Response.StatusCode = 500;
            await ctx.Response.WriteAsJsonAsync(new { error = "An unexpected server error occurred. The error was logged." });
        }
    }
});

// Migrate and seed on startup. A database outage must not terminate the process;
// log the error and keep serving (degraded) so Railway does not restart-loop.
try
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var boot = scope.ServiceProvider.GetRequiredService<BootstrapOptions>();
        var log = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await db.Database.MigrateAsync(cts.Token);
        await DbSeeder.SeedAsync(db, boot, app.Configuration, log);
    }
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Database migration/seed failed. App starts in degraded mode. Set ConnectionStrings:Default to a reachable SQL Server and redeploy.");
}

app.UseDefaultFiles();
app.UseStaticFiles();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.UseCors("ChoiCors");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapFallbackToFile("index.html");

// Simple liveness endpoint for platform health checks (no external dependencies).
app.MapGet("/health", () => Results.Ok(new { status = "ok", timeUtc = DateTime.UtcNow }));

// Safe database connectivity diagnostic (never exposes credentials or full connection string).
app.MapGet("/health/db", async (IConfiguration cfg, AppDbContext db) =>
{
    var hasDefaultConn = !string.IsNullOrWhiteSpace(cfg.GetConnectionString("DefaultConnection"));
    var hasDefault = !string.IsNullOrWhiteSpace(cfg.GetConnectionString("Default"));
    var source = hasDefaultConn ? "DefaultConnection" : (hasDefault ? "Default" : "None");
    try
    {
        await db.Database.OpenConnectionAsync();
        await db.Database.CloseConnectionAsync();
        var roles = await db.Roles.CountAsync();
        var users = await db.Users.CountAsync();
        return Results.Ok(new { ok = true, source, roles, users });
    }
    catch (Exception ex)
    {
        return Results.Ok(new { ok = false, source, errorType = ex.GetType().Name, error = ex.Message, inner = ex.InnerException?.Message });
    }
});

app.Run();

public partial class Program { }
