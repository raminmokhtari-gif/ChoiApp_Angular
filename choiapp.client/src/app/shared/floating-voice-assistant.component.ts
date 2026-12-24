import { Component, Input, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { VoiceService } from '../core/voice.service';
import { ApiService } from '../core/api.service';

@Component({
  selector: 'app-floating-voice-assistant',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="choi-voice-fab-wrap">
      @if (open()) {
        <div class="choi-voice-panel">
          <div class="choi-voice-header">
            <div>
              <strong>{{ agentName || 'Choi AI Assistant' }}</strong>
              <div class="choi-voice-sub">{{ userName || 'Authenticated User' }} · {{ voice.status() }}</div>
            </div>
            <div class="choi-voice-actions">
              <button type="button" class="choi-btn-sm" (click)="toggleMode()">
                {{ textMode() ? 'Voice' : 'Text' }}
              </button>
              <button type="button" class="choi-btn-sm" (click)="open.set(false)">✕</button>
            </div>
          </div>

          <div class="choi-voice-body">
            @if (voice.status() === 'recording' || voice.status() === 'speaking') {
              <div class="choi-waveform" [class.speaking]="voice.status() === 'speaking'">
                <span></span><span></span><span></span><span></span><span></span>
              </div>
            }
            @if (heardText()) {
              <div class="choi-bubble user"><strong>You:</strong> {{ heardText() }}</div>
            }
            @if (replyText()) {
              <div class="choi-bubble ai"><strong>AI:</strong> {{ replyText() }}</div>
            }
            @if (errorText()) {
              <div class="choi-bubble err">{{ errorText() }}</div>
            }
          </div>

          <div class="choi-voice-footer">
            @if (textMode()) {
              <form (ngSubmit)="sendText()" class="choi-text-form">
                <input [(ngModel)]="textInput" name="textInput" placeholder="Type a message..." />
                <button type="submit" [disabled]="busy()">Send</button>
              </form>
            } @else {
              <button type="button" class="choi-mic-btn" [class.active]="voice.status() === 'recording'" (click)="toggleMic()">
                {{ voice.status() === 'recording' ? 'Stop & Send' : 'Speak' }}
              </button>
            }
            @if (voice.status() === 'speaking') {
              <button type="button" class="choi-btn-sm" (click)="voice.stopSpeaking()">Stop</button>
            }
            @if (replyText()) {
              <button type="button" class="choi-btn-sm" (click)="repeatReply()">Repeat</button>
            }
          </div>
        </div>
      }

      <button type="button" class="choi-voice-fab" [class.pulse]="voice.status() !== 'idle'" (click)="open.set(!open())" title="Choi AI Voice Assistant">
        🎙️
      </button>
    </div>
  `,
  styles: [`
    .choi-voice-fab-wrap { position: fixed; right: 24px; bottom: 24px; z-index: 1000; display: flex; flex-direction: column; align-items: flex-end; gap: 12px; }
    .choi-voice-fab { width: 56px; height: 56px; border-radius: 50%; border: none; background: #0f172a; color: #fff; font-size: 22px; cursor: pointer; box-shadow: 0 8px 24px rgba(0,0,0,0.28); }
    .choi-voice-fab.pulse { outline: 3px solid #38bdf8; }
    .choi-voice-panel { width: 340px; max-width: calc(100vw - 32px); background: #0f172a; color: #e2e8f0; border: 1px solid #334155; border-radius: 12px; padding: 12px; box-shadow: 0 12px 32px rgba(0,0,0,0.4); }
    .choi-voice-header { display: flex; justify-content: space-between; align-items: center; border-bottom: 1px solid #1e293b; padding-bottom: 8px; margin-bottom: 8px; }
    .choi-voice-sub { font-size: 11px; color: #94a3b8; }
    .choi-voice-actions { display: flex; gap: 6px; }
    .choi-voice-body { max-height: 220px; overflow-y: auto; display: flex; flex-direction: column; gap: 8px; margin-bottom: 10px; }
    .choi-bubble { padding: 8px 10px; border-radius: 8px; font-size: 13px; line-height: 1.4; }
    .choi-bubble.user { background: #1e293b; align-self: flex-end; }
    .choi-bubble.ai { background: #0b3b5c; align-self: flex-start; }
    .choi-bubble.err { background: #7f1d1d; color: #fecaca; }
    .choi-voice-footer { display: flex; gap: 6px; align-items: center; }
    .choi-text-form { display: flex; gap: 6px; flex: 1; }
    .choi-text-form input { flex: 1; padding: 6px 8px; border-radius: 6px; border: 1px solid #334155; background: #1e293b; color: #fff; }
    .choi-mic-btn, .choi-btn-sm, .choi-text-form button { padding: 6px 10px; border-radius: 6px; border: 1px solid #334155; background: #1e293b; color: #fff; cursor: pointer; font-size: 12px; }
    .choi-mic-btn.active { background: #dc2626; border-color: #ef4444; }
    .choi-waveform { display: flex; gap: 4px; align-items: center; justify-content: center; height: 24px; }
    .choi-waveform span { width: 4px; height: 10px; background: #38bdf8; border-radius: 2px; animation: choiWave 0.8s infinite ease-in-out; }
    .choi-waveform.speaking span { background: #34d399; }
    .choi-waveform span:nth-child(2) { animation-delay: 0.1s; }
    .choi-waveform span:nth-child(3) { animation-delay: 0.2s; }
    .choi-waveform span:nth-child(4) { animation-delay: 0.3s; }
    .choi-waveform span:nth-child(5) { animation-delay: 0.4s; }
    @keyframes choiWave { 0%, 100% { height: 6px; } 50% { height: 22px; } }
  `]
})
export class FloatingVoiceAssistantComponent {
  @Input() agentId = '';
  @Input() agentName = '';
  @Input() userName = '';

  open = signal(false);
  textMode = signal(false);
  busy = signal(false);
  heardText = signal('');
  replyText = signal('');
  errorText = signal('');
  textInput = '';

  constructor(public voice: VoiceService, private api: ApiService) {}

  toggleMode() {
    this.textMode.set(!this.textMode());
  }

  async toggleMic() {
    this.errorText.set('');
    if (this.voice.status() === 'recording') {
      try {
        this.busy.set(true);
        const res = await this.voice.stopAndAsk(this.agentId || null, null);
        this.heardText.set(res.heard || '');
        this.replyText.set(res.reply || '');
        if (res.reply) await this.voice.speak(res.reply, this.agentId || null);
      } catch (e: any) {
        this.errorText.set(e?.message || 'Voice request failed.');
      } finally {
        this.busy.set(false);
      }
      return;
    }

    try {
      await this.voice.startRecording();
    } catch (e: any) {
      this.errorText.set(e?.message || 'Microphone permission denied or unavailable.');
    }
  }

  async sendText() {
    const q = this.textInput.trim();
    if (!q || this.busy()) return;
    this.errorText.set('');
    this.heardText.set(q);
    this.textInput = '';
    this.busy.set(true);
    try {
      const res: any = await this.api.post('/api/assistant/ask', { message: q, agentId: this.agentId || null });
      const reply = res?.reply || res?.content || '';
      this.replyText.set(reply);
    } catch (e: any) {
      this.errorText.set(e?.message || 'Assistant request failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async repeatReply() {
    const r = this.replyText();
    if (r) await this.voice.speak(r, this.agentId || null);
  }
}
