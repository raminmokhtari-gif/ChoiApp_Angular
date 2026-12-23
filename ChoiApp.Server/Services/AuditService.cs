using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using System.Security.Claims;

namespace ChoiApp.Server.Services;

public class AuditService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public AuditService(AppDbContext db, IHttpContextAccessor http)
    {
        _db = db; _http = http;
    }

    public async Task WriteAsync(Guid? userId, string action, string entityType, string? entityId = null, object? detail = null)
    {
        var ip = _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailJson = detail == null ? null : System.Text.Json.JsonSerializer.Serialize(detail),
            IpAddress = ip,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
    }
}

public static class ClaimsExtensions
{
    public static Guid? UserId(this ClaimsPrincipal user)
    {
        var s = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return Guid.TryParse(s, out var id) ? id : null;
    }

    public static bool HasPermission(this ClaimsPrincipal user, string perm) =>
        user.HasClaim("perm", perm) ||
        user.FindAll(ClaimTypes.Role).Any(r => Data.DbSeeder.PermissionsFor(r.Value).Contains(perm));
}
