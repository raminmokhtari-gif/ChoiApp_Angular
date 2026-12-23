using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/knowledge")]
[Authorize]
public class KnowledgeController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public KnowledgeController(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var kbs = await _db.KnowledgeBases.AsNoTracking().OrderBy(k => k.Name)
            .Select(k => new
            {
                k.Id, k.Name, k.Description, k.Scope, k.IsActive, k.CreatedAt,
                documents = k.Documents.OrderByDescending(d => d.CreatedAt).Select(d => new { d.Id, d.Title, d.SourceType, d.FileName, d.CreatedAt, chunks = d.Chunks.Count })
            }).ToListAsync();
        return Ok(kbs);
    }

    public record CreateKbRequest(string? Name, string? Description);

    [HttpPost("bases")]
    public async Task<IActionResult> CreateBase([FromBody] CreateKbRequest req)
    {
        if (!User.HasPermission("knowledge.manage")) return Forbid();
        if (string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { error = "Name is required." });
        var kb = new KnowledgeBase { Name = req.Name.Trim(), Description = req.Description, Scope = "organisation", IsActive = true, CreatedAt = DateTime.UtcNow };
        _db.KnowledgeBases.Add(kb);
        await _db.SaveChangesAsync();
        return Ok(new { kb.Id, kb.Name, kb.Description });
    }

    public record DocumentRequest(int KnowledgeBaseId, string? Title, string? Content, string? SourceType, string? FileName);

    [HttpPost("documents")]
    public async Task<IActionResult> AddDocument([FromBody] DocumentRequest req)
    {
        if (!User.HasPermission("knowledge.manage")) return Forbid();
        if (!await _db.KnowledgeBases.AnyAsync(k => k.Id == req.KnowledgeBaseId)) return NotFound(new { error = "Knowledge base was not found." });
        if (string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Content)) return BadRequest(new { error = "Title and content are required." });
        var doc = new KnowledgeDocument
        {
            KnowledgeBaseId = req.KnowledgeBaseId, Title = req.Title.Trim(), Content = req.Content,
            SourceType = string.IsNullOrWhiteSpace(req.SourceType) ? "text" : req.SourceType!, FileName = req.FileName,
            UploadedByUserId = User.UserId(), CreatedAt = DateTime.UtcNow
        };
        _db.KnowledgeDocuments.Add(doc);
        await _db.SaveChangesAsync();
        // Chunk by ~1000 characters on paragraph boundaries.
        var paragraphs = doc.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder(); var idx = 0; var chunkIndex = 0;
        foreach (var p in paragraphs)
        {
            if (sb.Length + p.Length > 1000 && sb.Length > 0)
            {
                _db.DocumentChunks.Add(new DocumentChunk { DocumentId = doc.Id, ChunkIndex = chunkIndex++, Content = sb.ToString().Trim(), TokenCount = sb.Length / 4, CreatedAt = DateTime.UtcNow });
                sb.Clear();
            }
            sb.AppendLine(p);
        }
        if (sb.Length > 0)
            _db.DocumentChunks.Add(new DocumentChunk { DocumentId = doc.Id, ChunkIndex = chunkIndex, Content = sb.ToString().Trim(), TokenCount = sb.Length / 4, CreatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "knowledge.document.add", "KnowledgeDocument", doc.Id.ToString(), new { doc.Title, chunks = chunkIndex + 1 });
        return Ok(new { doc.Id, doc.Title, chunks = chunkIndex + 1 });
    }

    [HttpDelete("documents/{id:int}")]
    public async Task<IActionResult> DeleteDocument(int id)
    {
        if (!User.HasPermission("knowledge.manage")) return Forbid();
        var doc = await _db.KnowledgeDocuments.FirstOrDefaultAsync(d => d.Id == id);
        if (doc == null) return NotFound(new { error = "Document was not found." });
        _db.KnowledgeDocuments.Remove(doc);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "knowledge.document.delete", "KnowledgeDocument", id.ToString(), new { doc.Title });
        return Ok(new { ok = true });
    }
}
