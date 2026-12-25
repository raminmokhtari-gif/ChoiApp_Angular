import { Component, EventEmitter, Input, OnInit, Output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ApiService } from '../core/api.service';
import { VoiceService } from '../core/voice.service';

type WizardStatus = 'Not Installed' | 'Checking' | 'Downloading' | 'Connected' | 'Failed' | 'Ready';

@Component({
  selector: 'app-enable-ai-wizard',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="choi-wiz-backdrop" (click)="close.emit()">
      <div class="choi-wiz" (click)="$event.stopPropagation()" role="dialog" aria-modal="true" aria-label="Enable AI Setup">
        <div class="choi-wiz-head">
          <div>
            <h3>{{ overallStatus() === 'Ready' ? 'Choi AI – Ready' : 'Enable AI · Automated Local Setup' }}</h3>
            <p>Status: <b>{{ overallStatus() }}</b> · {{ pcSpecs() || 'Checking PC specifications...' }}</p>
          </div>
          <button type="button" class="mini" (click)="close.emit()">✕</button>
        </div>

        <div class="choi-wiz-body">
          <div class="choi-wiz-status">
            <div><span>Local Agent:</span> <b [class.ok]="localAgentRunning()">{{ localAgentRunning() ? 'Running' : 'Not Installed / Stopped' }}</b></div>
            <div><span>Ollama:</span> <b [class.ok]="ollamaConnected()">{{ ollamaConnected() ? 'Running' : (ollamaInstalled() ? 'Stopped' : 'Not Installed') }}</b></div>
            <div><span>Qwen3:4b:</span> <b [class.ok]="modelInstalled()">{{ modelInstalled() ? 'Installed' : (pulling() ? 'Downloading...' : 'Not Installed') }}</b></div>
            <div><span>Cloud Runtime:</span> <b [class.ok]="runtimeDeviceOnline()">{{ runtimeDeviceOnline() ? 'Connected' : 'Offline' }}</b></div>
            <div><span>Voice I/O:</span> <b [class.ok]="voiceInputOk && voiceOutputOk">{{ voiceInputOk && voiceOutputOk ? 'Enabled' : 'Limited' }}</b></div>
            <div><span>Automation:</span> <b [class.ok]="automationOk()">{{ automationOk() ? 'Verified' : 'Pending Test' }}</b></div>
          </div>

          @if (!localAgentRunning()) {
            <div class="choi-wiz-card">
              <b>Install &amp; Start Choi Local AI Agent</b>
              <p>Railway cannot access your PC's local Ollama directly. Start the <b>Choi Local AI Agent</b> on your Windows/macOS PC, then click <b>Retry</b>:</p>
              <code class="choi-wiz-cmd">cd ChoiLocalAgent &amp;&amp; npm install &amp;&amp; npm start</code>
              <p style="margin-top:8px">Or use the lightweight runtime CLI:</p>
              <code class="choi-wiz-cmd">node ChoiLocalRuntime/choi-runtime.mjs --token &lt;PAIR_TOKEN&gt;</code>
            </div>
          }

          @if (localAgentRunning() && !ollamaInstalled()) {
            <div class="choi-wiz-card">
              <b>Install Ollama on Your PC</b>
              <p>Ollama was not detected on your computer. Download and install Ollama, then click <b>Retry</b>.</p>
              <a class="btn ghost" href="https://ollama.com/download/windows" target="_blank" rel="noopener">Download Ollama (Windows)</a>
            </div>
          }

          @if (lastReply()) {
            <div class="choi-wiz-ok"><b>AI Test Passed:</b> {{ lastReply() }}</div>
          }
          @if (automationReply()) {
            <div class="choi-wiz-ok"><b>Automation Verified:</b> {{ automationReply() }}</div>
          }
          @if (errorMsg()) {
            <div class="choi-wiz-err">{{ errorMsg() }}</div>
          }
        </div>

        <div class="choi-wiz-foot">
          <div class="choi-wiz-actions">
            <button type="button" class="btn primary" [disabled]="busy()" (click)="runAutoSetup()">
              {{ busy() ? 'Working…' : 'Enable AI' }}
            </button>
            <button type="button" class="btn ghost" [disabled]="busy()" (click)="detectAll()">Retry</button>
            <button type="button" class="btn ghost" [disabled]="busy() || !runtimeDeviceOnline()" (click)="testModel()">Test AI</button>
            <button type="button" class="btn ghost" [disabled]="busy()" (click)="testVoice()">Test Voice</button>
            <button type="button" class="btn ghost" [disabled]="busy()" (click)="testAutomation()">Test Automation</button>
            @if (runtimeDeviceOnline() || localAgentRunning()) {
              <button type="button" class="btn danger" [disabled]="busy()" (click)="disableAi()">Disable AI</button>
            }
          </div>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .choi-wiz-backdrop { position: fixed; inset: 0; background: rgba(10, 28, 56, 0.58); z-index: 1200; display: flex; align-items: center; justify-content: center; padding: 12px; }
    .choi-wiz { width: min(580px, 100%); max-height: 88dvh; display: flex; flex-direction: column; background: #fff; color: #0f2139; border-radius: 14px; box-shadow: 0 20px 50px rgba(10,28,56,.28); overflow: hidden; }
    .choi-wiz-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 14px 18px; border-bottom: 1px solid #e2e9f3; flex: none; }
    .choi-wiz-head h3 { margin: 0 0 2px; font-size: 16px; }
    .choi-wiz-head p { margin: 0; font-size: 12px; color: #64748b; }
    .choi-wiz-body { padding: 14px 18px; overflow-y: auto; flex: 1; display: flex; flex-direction: column; gap: 10px; }
    .choi-wiz-status { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 6px 12px; background: #f8fafc; border: 1px solid #e2e9f3; border-radius: 10px; padding: 10px 12px; font-size: 12.5px; }
    .choi-wiz-status span { color: #64748b; }
    .choi-wiz-status b.ok { color: #16a34a; }
    .choi-wiz-card { border: 1px solid #e2e9f3; border-radius: 10px; padding: 12px; font-size: 13px; }
    .choi-wiz-card p { margin: 6px 0 8px; color: #475569; }
    .choi-wiz-cmd { display: block; background: #0f2139; color: #e2e8f0; padding: 8px 10px; border-radius: 6px; font-size: 11.5px; overflow-x: auto; }
    .choi-wiz-actions { display: flex; flex-wrap: wrap; gap: 6px; }
    .choi-wiz-ok { padding: 8px 10px; border-radius: 6px; background: #dcfce7; color: #166534; font-size: 12.5px; }
    .choi-wiz-err { padding: 8px 10px; border-radius: 6px; background: #fee2e2; color: #991b1b; font-size: 12.5px; }
    .choi-wiz-foot { padding: 10px 18px; border-top: 1px solid #e2e9f3; background: #f8fafc; flex: none; }
  `]
})
export class EnableAiWizardComponent implements OnInit {
  private readonly agentBridge = 'http://127.0.0.1:41934';

  @Input() voiceInputOk = false;
  @Input() voiceOutputOk = false;
  @Output() close = new EventEmitter<void>();
  @Output() statusChanged = new EventEmitter<{ connected: boolean; installed: boolean; activated: boolean }>();

  busy = signal(false);
  overallStatus = signal<WizardStatus>('Checking');
  localAgentRunning = signal(false);
  ollamaInstalled = signal(false);
  ollamaConnected = signal(false);
  modelInstalled = signal(false);
  pulling = signal(false);
  runtimeDeviceOnline = signal(false);
  automationOk = signal(false);
  pcSpecs = signal('');
  lastReply = signal('');
  automationReply = signal('');
  errorMsg = signal('');

  constructor(private api: ApiService, private voice: VoiceService) {}

  ngOnInit() {
    this.detectAll();
  }

  async detectAll() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.overallStatus.set('Checking');
    try {
      const bridgeRes = await fetch(`${this.agentBridge}/status`).catch(() => null);
      if (bridgeRes && bridgeRes.ok) {
        const st = await bridgeRes.json();
        this.localAgentRunning.set(true);
        this.ollamaInstalled.set(!!st.ollamaInstalled);
        this.ollamaConnected.set(!!st.ollamaRunning);
        this.modelInstalled.set(!!st.qwenInstalled);
        this.pulling.set(!!st.pulling);
        if (st.specs) this.pcSpecs.set(`${st.specs.os} · ${st.specs.totalRamGb}GB RAM`);
      } else {
        this.localAgentRunning.set(false);
      }

      const devices: any[] = await this.api.get<any[]>('/api/runtime/devices').catch(() => []);
      const online = (devices || []).find(d => d.online && d.ollamaReachable);
      this.runtimeDeviceOnline.set(!!online);
      if (online) {
        this.ollamaConnected.set(true);
        const models: string[] = online.installedModelsJson ? JSON.parse(online.installedModelsJson) : [];
        if (models.some(m => m.toLowerCase().startsWith('qwen3:4b'))) this.modelInstalled.set(true);
      }

      if (!this.localAgentRunning() && !this.runtimeDeviceOnline()) {
        this.overallStatus.set('Not Installed');
      } else if (this.runtimeDeviceOnline() && this.modelInstalled()) {
        this.overallStatus.set('Connected');
      } else {
        this.overallStatus.set('Not Installed');
      }
      this.emitStatus();
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Environment detection failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async runAutoSetup() {
    this.busy.set(true);
    this.errorMsg.set('');
    try {
      await this.detectAll();
      if (!this.localAgentRunning()) {
        this.errorMsg.set('Start Choi Local AI Agent on your PC first (see instructions above), then click Enable AI again.');
        this.overallStatus.set('Failed');
        return;
      }
      if (!this.ollamaInstalled()) {
        this.errorMsg.set('Ollama is not installed on your PC. Download and install Ollama, then click Enable AI again.');
        this.overallStatus.set('Failed');
        return;
      }
      if (!this.ollamaConnected()) {
        const startRes = await fetch(`${this.agentBridge}/start-ollama`, { method: 'POST' });
        const st = await startRes.json();
        this.ollamaConnected.set(!!st.ollamaRunning);
        if (!st.ollamaRunning) {
          this.errorMsg.set('Could not start Ollama service. Start Ollama manually and retry.');
          this.overallStatus.set('Failed');
          return;
        }
      }
      if (!this.modelInstalled()) {
        this.overallStatus.set('Downloading');
        this.pulling.set(true);
        await fetch(`${this.agentBridge}/pull-qwen`, { method: 'POST' });
        for (let i = 0; i < 60; i++) {
          await new Promise(r => setTimeout(r, 3000));
          const st = await (await fetch(`${this.agentBridge}/status`)).json();
          this.pulling.set(!!st.pulling);
          if (st.qwenInstalled) { this.modelInstalled.set(true); break; }
          if (!st.pulling && st.lastError) throw new Error(st.lastError);
        }
      }
      if (!this.runtimeDeviceOnline()) {
        const pair: any = await this.api.post('/api/runtime/pair', { deviceName: this.pcSpecs() || 'Customer PC' });
        const pRes = await fetch(`${this.agentBridge}/pair`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ runtimeToken: pair.runtimeToken })
        });
        const pData = await pRes.json();
        this.runtimeDeviceOnline.set(!!pData.cloudConnected);
      }
      await this.testModel();
      await this.testAutomation();
      if (this.runtimeDeviceOnline() && this.modelInstalled() && this.lastReply() && this.automationOk()) {
        this.overallStatus.set('Ready');
      }
      this.emitStatus();
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Automated setup failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async testModel() {
    this.busy.set(true);
    this.errorMsg.set('');
    try {
      const res: any = await this.api.post('/api/models/test', { model: 'qwen3:4b', prompt: 'Reply with OK.' });
      const reply = (res?.content || '').trim();
      if (!reply) throw new Error('Model returned an empty response.');
      this.lastReply.set(reply);
      if (this.automationOk()) this.overallStatus.set('Ready');
      this.emitStatus();
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'AI response test failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async testVoice() {
    this.errorMsg.set('');
    if (!this.voice.ttsAvailable) {
      this.errorMsg.set('Browser speech synthesis is unavailable in this browser. Use Chrome or Edge.');
      return;
    }
    try {
      await this.voice.speak('Choi AI voice output is ready.', null, null);
    } catch (e: any) {
      this.errorMsg.set(e?.message || 'Voice test failed.');
    }
  }

  async testAutomation() {
    this.busy.set(true);
    this.errorMsg.set('');
    try {
      const res: any = await this.api.post('/api/runtime/test-automation', {});
      this.automationOk.set(!!res?.ok);
      this.automationReply.set(res?.result || 'Authorized tools verified.');
      if (this.lastReply()) this.overallStatus.set('Ready');
      this.emitStatus();
    } catch (e: any) {
      this.automationOk.set(false);
      this.errorMsg.set(e?.message || 'Automation test failed.');
    } finally {
      this.busy.set(false);
    }
  }

  async disableAi() {
    this.busy.set(true);
    try {
      const devices: any[] = await this.api.get<any[]>('/api/runtime/devices').catch(() => []);
      for (const d of devices) {
        await this.api.del(`/api/runtime/devices/${d.id}`).catch(() => {});
      }
      if (this.localAgentRunning()) {
        await fetch(`${this.agentBridge}/disconnect`, { method: 'POST' }).catch(() => {});
      }
      this.runtimeDeviceOnline.set(false);
      this.lastReply.set('');
      this.automationOk.set(false);
      this.overallStatus.set('Not Installed');
      this.emitStatus();
    } finally {
      this.busy.set(false);
    }
  }

  private emitStatus() {
    this.statusChanged.emit({
      connected: this.runtimeDeviceOnline(),
      installed: this.modelInstalled(),
      activated: this.overallStatus() === 'Ready'
    });
  }
}
