import { Component, EventEmitter, Input, Output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ApiService } from '../core/api.service';

type WizardStatus = 'Not Installed' | 'Checking' | 'Downloading' | 'Connected' | 'Failed' | 'Ready';

@Component({
  selector: 'app-enable-ai-wizard',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="choi-wiz-backdrop" (click)="close.emit()">
      <div class="choi-wiz" (click)="$event.stopPropagation()" role="dialog" aria-modal="true" aria-label="Enable AI Wizard">
        <div class="choi-wiz-head">
          <div>
            <h3>Enable AI · Local Qwen3:4b Setup</h3>
            <p>Step {{ step() }} of 5 · Status: <b>{{ overallStatus() }}</b></p>
          </div>
          <button type="button" class="mini" (click)="close.emit()">✕</button>
        </div>

        <div class="choi-wiz-tabs">
          <button type="button" [class.active]="step() === 1" (click)="step.set(1)">1. Ollama</button>
          <button type="button" [class.active]="step() === 2" (click)="step.set(2)">2. Qwen3:4b</button>
          <button type="button" [class.active]="step() === 3" (click)="step.set(3)">3. Runtime</button>
          <button type="button" [class.active]="step() === 4" (click)="step.set(4)">4. Pair</button>
          <button type="button" [class.active]="step() === 5" (click)="step.set(5)">5. Test</button>
        </div>

        <div class="choi-wiz-body">
          <div class="choi-wiz-status">
            <div><span>Ollama:</span> <b>{{ ollamaConnected() ? 'Connected' : 'Not Installed' }}</b></div>
            <div><span>Qwen3:4b:</span> <b>{{ modelInstalled() ? 'Installed' : 'Not Installed' }}</b></div>
            <div><span>Runtime:</span> <b>{{ runtimeDeviceOnline() ? 'Connected' : 'Offline' }}</b></div>
            <div><span>Voice I/O:</span> <b>{{ voiceInputOk && voiceOutputOk ? 'Enabled' : 'Limited' }}</b></div>
          </div>

          @if (step() === 1) {
            <div class="choi-wiz-card">
              <b>Step 1 · Detect Ollama on Your PC (127.0.0.1:11434)</b>
              <p>Install Ollama for Windows if not installed, then start it and click <b>Check Ollama</b>.</p>
              <div class="choi-wiz-actions">
                <button type="button" class="btn primary" [disabled]="busy()" (click)="checkOllama()">{{ busy() ? 'Checking…' : 'Check Ollama' }}</button>
                <a class="btn ghost" href="https://ollama.com/download/windows" target="_blank" rel="noopener">Download Ollama</a>
              </div>
            </div>
          }

          @if (step() === 2) {
            <div class="choi-wiz-card">
              <b>Step 2 · Install Default Model (qwen3:4b)</b>
              <p>Run <code>ollama pull qwen3:4b</code> or click Download Model if Ollama is running locally.</p>
              <div class="choi-wiz-actions">
                <button type="button" class="btn primary" [disabled]="busy() || modelInstalled()" (click)="pullModel()">{{ modelInstalled() ? 'Already Installed' : 'Download qwen3:4b' }}</button>
                <button type="button" class="btn ghost" [disabled]="busy()" (click)="checkOllama()">Verify Model</button>
              </div>
            </div>
          }

          @if (step() === 3) {
            <div class="choi-wiz-card">
              <b>Step 3 · Choi Local AI Runtime</b>
              <p>Railway cannot reach your PC's localhost directly. Run the lightweight outbound runtime (Node.js 18+):</p>
              <code class="choi-wiz-cmd">node ChoiLocalRuntime/choi-runtime.mjs --token &lt;PAIRING_TOKEN&gt;</code>
            </div>
          }

          @if (step() === 4) {
            <div class="choi-wiz-card">
              <b>Step 4 · Pair PC Securely with Choi Cloud</b>
              <p>Generate a pairing token, start <code>choi-runtime.mjs</code> on your PC, then click <b>Verify Connection</b>.</p>
              <div class="choi-wiz-actions">
                <button type="button" class="btn primary" [disabled]="busy()" (click)="pairRuntime()">Generate Token</button>
                <button type="button" class="btn ghost" [disabled]="busy()" (click)="checkPairedDevices()">Verify Connection</button>
              </div>
              @if (pairingToken()) {
                <code class="choi-wiz-cmd">node ChoiLocalRuntime/choi-runtime.mjs --token {{ pairingToken() }}</code>
              }
              @if (runtimeDeviceOnline()) {
                <div class="choi-wiz-ok">Connected PC: <b>{{ runtimeDeviceName() }}</b></div>
              }
            </div>
          }

          @if (step() === 5) {
            <div class="choi-wiz-card">
              <b>Step 5 · Test Qwen3:4b &amp; Activate AI Agents</b>
              <p>AI is marked <b>Ready</b> only after a real generation test passes.</p>
              <div class="choi-wiz-actions">
                <button type="button" class="btn primary" [disabled]="busy()" (click)="testModel()">Test &amp; Activate</button>
              </div>
              @if (activated()) {
                <div class="choi-wiz-ok"><b>Ready!</b> {{ modelName() }} responded: {{ lastReply() }}</div>
              }
            </div>
          }

          @if (errorMsg()) {
            <div class="choi-wiz-err">{{ errorMsg() }}</div>
          }
        </div>

        <div class="choi-wiz-foot">
          <button type="button" class="btn ghost" [disabled]="step() <= 1" (click)="step.set(step() - 1)">Back</button>
          <button type="button" class="btn primary" [disabled]="step() >= 5" (click)="step.set(step() + 1)">Next</button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .choi-wiz-backdrop { position: fixed; inset: 0; background: rgba(10, 28, 56, 0.58); z-index: 1200; display: flex; align-items: center; justify-content: center; padding: 12px; }
    .choi-wiz { width: min(540px, 100%); max-height: 88dvh; display: flex; flex-direction: column; background: #fff; color: #0f2139; border-radius: 14px; box-shadow: 0 20px 50px rgba(10,28,56,.28); overflow: hidden; }
    .choi-wiz-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 14px 18px; border-bottom: 1px solid #e2e9f3; flex: none; }
    .choi-wiz-head h3 { margin: 0 0 2px; font-size: 16px; }
    .choi-wiz-head p { margin: 0; font-size: 12px; color: #64748b; }
    .choi-wiz-tabs { display: flex; gap: 4px; padding: 8px 14px; background: #f8fafc; border-bottom: 1px solid #e2e9f3; overflow-x: auto; flex: none; }
    .choi-wiz-tabs button { border: 1px solid #dbe4f0; background: #fff; color: #475569; border-radius: 8px; padding: 5px 10px; font-size: 12px; font-weight: 600; white-space: nowrap; cursor: pointer; }
    .choi-wiz-tabs button.active { background: #2563eb; color: #fff; border-color: #2563eb; }
    .choi-wiz-body { padding: 14px 18px; overflow-y: auto; flex: 1; display: flex; flex-direction: column; gap: 12px; }
    .choi-wiz-status { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 6px 12px; background: #f8fafc; border: 1px solid #e2e9f3; border-radius: 10px; padding: 10px 12px; font-size: 12.5px; }
    .choi-wiz-status span { color: #64748b; }
    .choi-wiz-card { border: 1px solid #e2e9f3; border-radius: 10px; padding: 12px; font-size: 13px; }
    .choi-wiz-card p { margin: 6px 0 10px; color: #475569; }
    .choi-wiz-cmd { display: block; background: #0f2139; color: #e2e8f0; padding: 8px 10px; border-radius: 6px; margin-top: 8px; font-size: 11.5px; overflow-x: auto; }
    .choi-wiz-actions { display: flex; flex-wrap: wrap; gap: 8px; }
    .choi-wiz-ok { margin-top: 10px; padding: 8px 10px; border-radius: 6px; background: #dcfce7; color: #166534; font-size: 12.5px; }
    .choi-wiz-err { padding: 8px 10px; border-radius: 6px; background: #fee2e2; color: #991b1b; font-size: 12.5px; }
    .choi-wiz-foot { display: flex; justify-content: space-between; padding: 10px 18px; border-top: 1px solid #e2e9f3; background: #f8fafc; flex: none; }
  `]
})
export class EnableAiWizardComponent {
  @Input() voiceInputOk = false;
  @Input() voiceOutputOk = false;
  @Output() close = new EventEmitter<void>();
  @Output() statusChanged = new EventEmitter<{ connected: boolean; installed: boolean; activated: boolean }>();

  step = signal(1);
  busy = signal(false);
  overallStatus = signal<WizardStatus>('Not Installed');
  ollamaConnected = signal(false);
  modelInstalled = signal(false);
  activated = signal(false);
  modelName = signal('qwen3:4b');
  lastReply = signal('');
  errorMsg = signal('');
  pairingToken = signal('');
  runtimeDeviceOnline = signal(false);
  runtimeDeviceName = signal('');

  constructor(private api: ApiService) {}

  async checkOllama() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.overallStatus.set('Checking');
    try {
      const localRes = await fetch('http://127.0.0.1:11434/api/tags').catch(() => null);
      if (localRes && localRes.ok) {
        const data = await localRes.json();
        const models: string[] = (data?.models || []).map((m: any) => m.name || '');
        const hasQwen = models.some(n => n.toLowerCase().startsWith('qwen3:4b'));
        this.ollamaConnected.set(true);
        this.modelInstalled.set(hasQwen);
        this.overallStatus.set(hasQwen ? 'Connected' : 'Not Installed');
        this.statusChanged.emit({ connected: true, installed: hasQwen, activated: this.activated() });
        return;
      }
      const res: any = await this.api.get('/api/models/ollama/status');
      const reachable = !!res?.reachable;
      const models: string[] = (res?.models || []).map((m: any) => m.name || '');
      const hasQwen = models.some((n: string) => n.toLowerCase().startsWith('qwen3:4b'));
      this.ollamaConnected.set(reachable);
      this.modelInstalled.set(hasQwen);
      this.overallStatus.set(reachable ? (hasQwen ? 'Connected' : 'Not Installed') : 'Failed');
      if (!reachable) this.errorMsg.set(res?.error || 'Ollama not reachable on 127.0.0.1:11434. Install/start Ollama or use Step 4 Runtime.');
      this.statusChanged.emit({ connected: reachable, installed: hasQwen, activated: this.activated() });
    } catch (e: any) {
      this.ollamaConnected.set(false);
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Could not reach Ollama at http://127.0.0.1:11434.');
    } finally {
      this.busy.set(false);
    }
  }

  async pullModel() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.overallStatus.set('Downloading');
    try {
      const res = await fetch('http://127.0.0.1:11434/api/pull', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ name: 'qwen3:4b', stream: false })
      });
      if (!res.ok) throw new Error(await res.text());
      this.modelInstalled.set(true);
      this.overallStatus.set('Connected');
      this.statusChanged.emit({ connected: true, installed: true, activated: this.activated() });
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Model download failed. Run "ollama pull qwen3:4b" in your terminal.');
    } finally {
      this.busy.set(false);
    }
  }

  async pairRuntime() {
    this.busy.set(true);
    this.errorMsg.set('');
    try {
      const res: any = await this.api.post('/api/runtime/pair', { deviceName: 'Windows PC' });
      this.pairingToken.set(res?.runtimeToken || '');
    } catch (e: any) {
      this.errorMsg.set(e?.message || 'Failed to generate pairing token.');
    } finally {
      this.busy.set(false);
    }
  }

  async checkPairedDevices() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.overallStatus.set('Checking');
    try {
      const list: any[] = await this.api.get('/api/runtime/devices');
      const online = (list || []).find(d => d.online && d.ollamaReachable);
      this.runtimeDeviceOnline.set(!!online);
      this.runtimeDeviceName.set(online?.deviceName || '');
      if (online) {
        this.ollamaConnected.set(true);
        const models: string[] = online.installedModelsJson ? JSON.parse(online.installedModelsJson) : [];
        const hasQwen = models.some((n: string) => n.toLowerCase().startsWith('qwen3:4b'));
        this.modelInstalled.set(hasQwen);
        this.overallStatus.set('Connected');
        this.statusChanged.emit({ connected: true, installed: hasQwen, activated: this.activated() });
      } else {
        this.overallStatus.set('Failed');
        this.errorMsg.set('No online Local Runtime detected yet. Run choi-runtime.mjs with your pairing token.');
      }
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Failed to check runtime devices.');
    } finally {
      this.busy.set(false);
    }
  }

  async testModel() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.activated.set(false);
    this.overallStatus.set('Checking');
    try {
      if (this.runtimeDeviceOnline()) {
        const res: any = await this.api.post('/api/models/test', { model: 'qwen3:4b', prompt: 'Reply with OK.' });
        const reply = (res?.content || '').trim();
        if (!reply) throw new Error('Model returned an empty response.');
        this.lastReply.set(reply);
      } else {
        const res = await fetch('http://127.0.0.1:11434/api/generate', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ model: 'qwen3:4b', prompt: 'Reply with OK.', stream: false })
        });
        if (!res.ok) throw new Error(await res.text());
        const data = await res.json();
        const reply = (data?.response || '').trim();
        if (!reply) throw new Error('Model returned an empty response.');
        this.lastReply.set(reply);
      }
      this.activated.set(true);
      this.overallStatus.set('Ready');
      this.statusChanged.emit({ connected: true, installed: true, activated: true });
    } catch (e: any) {
      this.overallStatus.set('Failed');
      this.errorMsg.set(e?.message || 'Model response test failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
