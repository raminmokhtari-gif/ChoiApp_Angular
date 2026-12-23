using System.Security.Claims;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/voice")]
[Authorize]
public class VoiceController : ControllerBase
{
    private readonly VoiceService _voice;
    private readonly AssistantService _assistant;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public VoiceController(VoiceService voice, AssistantService assistant, AppDbContext db, AuditService audit)
    {
        _voice = voice; _assistant = assistant; _db = db; _audit = audit;
    }

    public record SpeakRequest(string? Text, string? AgentId);

    [HttpPost("transcribe")]
    [RequestSizeLimit(25_000_000)]
    public async Task<IActionResult> Transcribe(IFormFile? file, [FromForm] string? agentId, [FromForm] Guid? sessionId)
    {
        if (!User.HasPermission("voice.use")) return Forbid();
        if (file == null || file.Length == 0) return BadRequest(new { error = "No audio file was received." });
        var uid = User.UserId()!.Value;
        VoiceSession? session = null;
        if (sessionId.HasValue) session = await _db.VoiceSessions.FirstOrDefaultAsync(s => s.Id == sessionId.Value && s.UserId == uid);
        if (session == null)
        {
            AIAgent? agent = null;
            if (!string.IsNullOrWhiteSpace(agentId)) agent = await _db.AIAgents.FirstOrDefaultAsync(a => a.AgentId == agentId);
            session = new VoiceSession
            {
                UserId = uid, AgentRefId = agent?.Id, Status = "Active",
                SttProvider = "openai-compatible", TtsProvider = _voice.TtsConfigured ? "openai-compatible" : "",
                StartedAt = DateTime.UtcNow
            };
            _db.VoiceSessions.Add(session);
            await _db.SaveChangesAsync();
        }
        using var stream = file.OpenReadStream();
        var text = await _voice.TranscribeAsync(stream, file.FileName, file.ContentType);
        _db.VoiceTranscripts.Add(new VoiceTranscript { VoiceSessionId = session.Id, Speaker = "user", Text = text, CreatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(uid, "voice.transcribe", "VoiceSession", session.Id.ToString(), new { length = text.Length });
        return Ok(new { sessionId = session.Id, text });
    }

    [HttpPost("ask")]
    [RequestSizeLimit(25_000_000)]
    public async Task<IActionResult> Ask(IFormFile? file, [FromForm] string? agentId, [FromForm] Guid? conversationId)
    {
        if (!User.HasPermission("voice.use") || !User.HasPermission("assistant.use")) return Forbid();
        if (file == null || file.Length == 0) return BadRequest(new { error = "No audio file was received." });
        var uid = User.UserId()!.Value;
        AIAgent? agent = null;
        if (!string.IsNullOrWhiteSpace(agentId))
        {
            agent = await _db.AIAgents.FirstOrDefaultAsync(a => a.AgentId == agentId);
            if (agent == null) return NotFound(new { error = $"Agent {agentId} was not found." });
        }

        var session = new VoiceSession
        {
            UserId = uid, AgentRefId = agent?.Id, ConversationId = conversationId, Status = "Active",
            SttProvider = "openai-compatible", TtsProvider = _voice.TtsConfigured ? "openai-compatible" : "",
            StartedAt = DateTime.UtcNow
        };
        _db.VoiceSessions.Add(session);
        await _db.SaveChangesAsync();

        string heard;
        using (var stream = file.OpenReadStream())
            heard = await _voice.TranscribeAsync(stream, file.FileName, file.ContentType);
        _db.VoiceTranscripts.Add(new VoiceTranscript { VoiceSessionId = session.Id, Speaker = "user", Text = heard, CreatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        if (string.IsNullOrWhiteSpace(heard))
        {
            session.EndedAt = DateTime.UtcNow;
            session.Status = "NoSpeech";
            await _db.SaveChangesAsync();
            return Ok(new { sessionId = session.Id, conversationId, heard = "", reply = "", message = "No speech was detected. Try again and speak clearly." });
        }

        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        var perms = User.FindAll("perm").Select(c => c.Value).ToList();
        var (conv, _, assistantMsg, result) = await _assistant.ChatAsync(
            uid, User.Identity?.Name, roles, perms, heard, agent?.AgentId, conversationId, "voice");

        _db.VoiceTranscripts.Add(new VoiceTranscript { VoiceSessionId = session.Id, Speaker = "assistant", Text = assistantMsg.Content, CreatedAt = DateTime.UtcNow });
        session.ConversationId = conv.Id;
        session.EndedAt = DateTime.UtcNow;
        session.Status = "Completed";
        await _db.SaveChangesAsync();

        return Ok(new
        {
            sessionId = session.Id,
            conversationId = conv.Id,
            heard,
            reply = assistantMsg.Content,
            agentId = assistantMsg.AgentId,
            model = result.Model,
            ttsConfigured = _voice.TtsConfigured
        });
    }

    [HttpPost("speak")]
    public async Task<IActionResult> Speak([FromBody] SpeakRequest req)
    {
        if (!User.HasPermission("voice.use")) return Forbid();
        if (string.IsNullOrWhiteSpace(req.Text)) return BadRequest(new { error = "No text to speak." });
        var text = req.Text!.Length > 4000 ? req.Text[..4000] : req.Text;
        string? voiceId = null;
        if (!string.IsNullOrWhiteSpace(req.AgentId))
            voiceId = await _db.AIAgents.Where(a => a.AgentId == req.AgentId).Select(a => a.VoiceId).FirstOrDefaultAsync();
        var (audio, contentType) = await _voice.SynthesizeAsync(text, voiceId);
        return File(audio, contentType);
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions()
    {
        if (!User.HasPermission("voice.use")) return Forbid();
        var uid = User.UserId();
        var list = await _db.VoiceSessions.AsNoTracking().Where(s => s.UserId == uid).OrderByDescending(s => s.StartedAt).Take(30)
            .Select(s => new
            {
                s.Id, s.Status, s.StartedAt, s.EndedAt, s.ConversationId,
                agentId = s.Agent != null ? s.Agent.AgentId : null,
                transcripts = s.Transcripts.OrderBy(t => t.CreatedAt).Select(t => new { t.Speaker, t.Text, t.CreatedAt })
            }).ToListAsync();
        return Ok(list);
    }

    [HttpGet("status")]
    public IActionResult Status()
    {
        if (!User.HasPermission("voice.use")) return Forbid();
        return Ok(new { sttConfigured = _voice.SttConfigured, ttsConfigured = _voice.TtsConfigured });
    }
}
