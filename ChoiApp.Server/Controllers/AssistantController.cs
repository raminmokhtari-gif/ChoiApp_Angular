using ChoiApp.Server.Data;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/assistant")]
[Authorize]
public class AssistantController : ControllerBase
{
    private readonly AssistantService _assistant;
    private readonly AppDbContext _db;
    public AssistantController(AssistantService assistant, AppDbContext db) { _assistant = assistant; _db = db; }

    public record ChatRequest(string? Message, string? AgentId, Guid? ConversationId);

    [HttpPost("chat")]
    public async Task<IActionResult> Chat([FromBody] ChatRequest req)
    {
        if (!User.HasPermission("assistant.use")) return Forbid();
        var roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var perms = User.FindAll("perm").Select(c => c.Value).ToList();
        var (conversation, userMsg, assistantMsg, result) = await _assistant.ChatAsync(
            User.UserId()!.Value, User.Identity?.Name, roles, perms, req.Message ?? "", req.AgentId, req.ConversationId, "text");
        return Ok(new
        {
            conversationId = conversation.Id,
            userMessageId = userMsg.Id,
            reply = assistantMsg.Content,
            agentId = assistantMsg.AgentId,
            model = result.Model,
            tokens = result.PromptTokens + result.CompletionTokens,
            durationMs = result.DurationMs,
            createdAt = assistantMsg.CreatedAt
        });
    }

    [HttpGet("conversations")]
    public async Task<IActionResult> Conversations()
    {
        if (!User.HasPermission("assistant.use")) return Forbid();
        var id = User.UserId();
        var list = await _db.Conversations.AsNoTracking().Where(c => c.UserId == id).OrderByDescending(c => c.UpdatedAt).Take(30)
            .Select(c => new { c.Id, c.Title, c.Channel, c.AgentRefId, agentId = c.Agent != null ? c.Agent.AgentId : null, c.CreatedAt, c.UpdatedAt, messages = c.Messages.Count })
            .ToListAsync();
        return Ok(list);
    }

    [HttpGet("conversations/{id:guid}")]
    public async Task<IActionResult> Conversation(Guid id)
    {
        if (!User.HasPermission("assistant.use")) return Forbid();
        var uid = User.UserId();
        var c = await _db.Conversations.AsNoTracking().Include(x => x.Messages).FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid);
        if (c == null) return NotFound(new { error = "Conversation was not found." });
        return Ok(new
        {
            c.Id, c.Title, c.Channel, c.CreatedAt, c.UpdatedAt,
            messages = c.Messages.OrderBy(m => m.CreatedAt).Select(m => new { m.Id, m.Role, m.Content, m.AgentId, m.CreatedAt })
        });
    }

    [HttpDelete("conversations/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (!User.HasPermission("assistant.use")) return Forbid();
        var uid = User.UserId();
        var c = await _db.Conversations.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid);
        if (c == null) return NotFound(new { error = "Conversation was not found." });
        _db.Conversations.Remove(c);
        await _db.SaveChangesAsync();
        return Ok(new { ok = true });
    }
}
