using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/customers")]
[Authorize]
public class CustomersController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public CustomersController(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] string? status)
    {
        if (!User.HasPermission("customers.view")) return Forbid();
        var query = _db.Customers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(c => c.Name.Contains(term) || (c.Email != null && c.Email.Contains(term)) || (c.City != null && c.City.Contains(term)) || (c.Country != null && c.Country.Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);
        var list = await query.OrderByDescending(c => c.UpdatedAt).Select(c => new
        {
            c.Id, c.Name, c.Email, c.Phone, c.City, c.Country, c.Status, c.Notes, c.CreatedAt, c.UpdatedAt,
            openCases = _db.WorkflowExecutions.Count(e => e.CustomerId == c.Id && (e.Status == "InProgress" || e.Status == "WaitingApproval" || e.Status == "WaitingManual" || e.Status == "Failed")),
            totalCases = _db.WorkflowExecutions.Count(e => e.CustomerId == c.Id)
        }).ToListAsync();
        return Ok(list);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!User.HasPermission("customers.view")) return Forbid();
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound(new { error = "Customer was not found." });
        var cases = await _db.WorkflowExecutions.AsNoTracking().Where(e => e.CustomerId == id).OrderByDescending(e => e.UpdatedAt)
            .Select(e => new { e.Id, e.CaseNumber, e.Status, workflowCode = e.Workflow!.WorkflowCode, workflowName = e.Workflow.Name, e.UpdatedAt }).ToListAsync();
        return Ok(new { c.Id, c.Name, c.Email, c.Phone, c.City, c.Country, c.Status, c.Notes, c.CreatedAt, c.UpdatedAt, cases });
    }

    public record CustomerRequest(string? Name, string? Email, string? Phone, string? City, string? Country, string? Status, string? Notes);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CustomerRequest req)
    {
        if (!User.HasPermission("customers.manage")) return Forbid();
        var err = Validate(req);
        if (err != null) return BadRequest(new { error = err });
        if (await _db.Customers.AnyAsync(c => c.Name == req.Name!.Trim())) return Conflict(new { error = "A customer with this name already exists." });
        var c = new Customer
        {
            Name = req.Name!.Trim(), Email = req.Email?.Trim(), Phone = req.Phone?.Trim(), City = req.City?.Trim(),
            Country = req.Country?.Trim(), Status = string.IsNullOrWhiteSpace(req.Status) ? "Active" : req.Status!, Notes = req.Notes,
            CreatedByUserId = User.UserId()!.Value, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        _db.Customers.Add(c);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "customer.create", "Customer", c.Id.ToString(), new { c.Name });
        return CreatedAtAction(nameof(Get), new { id = c.Id }, new { c.Id, c.Name, c.Email, c.Phone, c.City, c.Country, c.Status, c.Notes });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] CustomerRequest req)
    {
        if (!User.HasPermission("customers.manage")) return Forbid();
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound(new { error = "Customer was not found." });
        var err = Validate(req);
        if (err != null) return BadRequest(new { error = err });
        var name = req.Name!.Trim();
        if (await _db.Customers.AnyAsync(x => x.Id != id && x.Name == name)) return Conflict(new { error = "A customer with this name already exists." });
        c.Name = name; c.Email = req.Email?.Trim(); c.Phone = req.Phone?.Trim(); c.City = req.City?.Trim();
        c.Country = req.Country?.Trim(); c.Status = string.IsNullOrWhiteSpace(req.Status) ? c.Status : req.Status!; c.Notes = req.Notes;
        c.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "customer.update", "Customer", c.Id.ToString(), new { c.Name, c.Status });
        return Ok(new { c.Id, c.Name, c.Email, c.Phone, c.City, c.Country, c.Status, c.Notes });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!User.HasPermission("customers.manage")) return Forbid();
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound(new { error = "Customer was not found." });
        var hasCases = await _db.WorkflowExecutions.AnyAsync(e => e.CustomerId == id);
        if (hasCases)
        {
            c.Status = "Inactive";
            c.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await _audit.WriteAsync(User.UserId(), "customer.deactivate", "Customer", c.Id.ToString(), new { c.Name });
            return Ok(new { ok = true, deactivated = true, message = "Customer has cases and was marked Inactive." });
        }
        _db.Customers.Remove(c);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "customer.delete", "Customer", id.ToString(), new { c.Name });
        return Ok(new { ok = true, deleted = true });
    }

    private static string? Validate(CustomerRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) return "Customer name is required.";
        if (req.Name.Length > 160) return "Customer name is too long.";
        if (!string.IsNullOrWhiteSpace(req.Email) && (!req.Email.Contains('@') || req.Email.Length > 160)) return "Enter a valid email address.";
        var statuses = new[] { "Active", "Inactive", "Pending check" };
        if (!string.IsNullOrWhiteSpace(req.Status) && !statuses.Contains(req.Status)) return "Status must be Active, Inactive or Pending check.";
        return null;
    }
}
