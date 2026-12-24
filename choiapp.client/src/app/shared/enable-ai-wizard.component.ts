import { Component, EventEmitter, Input, Output, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ApiService } from '../core/api.service';

@Component({
  selector: 'app-enable-ai-wizard',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="choi-wiz-backdrop" (click)="close.emit()">
      <div class="choi-wiz" (click)="$event.stopPropagation()" role="dialog" aria-modal="true" aria-label="Enable AI Wizard">
        <div class="choi-wiz-head">
          <div>
            <h3>Enable AI · Local Qwen3 4B Setup</h3>
            <p>Connect your local Ollama &amp; <code>qwen3:4b</code> model to Choi AI Business Operations.</p>
          </div>
          <button type="button" class="mini" (click)="close.emit()">Close</button>
        </div>

        <div class="choi-wiz-status">
          <div><b>AI Provider:</b> Ollama</div>
          <div><b>Model:</b> Qwen3 4B (<code>qwen3:4b</code>)</div>
          <div><b>Model Status:</b> <span class="pg-tag" [class.off]="!modelInstalled()">{{ modelInstalled() ? 'Installed' : 'Not Installed' }}</span></div>
          <div><b>Runtime Status:</b> <span class="pg-tag" [class.off]="!ollamaConnected()">{{ ollamaConnected() ? 'Connected' : 'Disconnected' }}</span></div>
          <div><b>Device Status:</b> <span class="pg-tag" [class.off]="!ollamaConnected()">{{ ollamaConnected() ? 'Online' : 'Offline' }}</span></div>
          <div><b>Voice Input:</b> <span class="pg-tag" [class.off]="!voiceInputOk">{{ voiceInputOk ? 'Enabled' : 'Disabled' }}</span></div>
          <div><b>Voice Output:</b> <span class="pg-tag" [class.off]="!voiceOutputOk">{{ voiceOutputOk ? 'Enabled' : 'Disabled' }}</span></div>
        </div>

        <div class="choi-wiz-steps">
          <div class="choi-wiz-step">
            <b>Step 1 · Detect Local Ollama (<code>127.0.0.1:11434</code>)</b>
            <p>Railway cannot reach your PC's localhost directly. This check tests Ollama from your browser or local server.</p>
            <div class="choi-wiz-actions">
              <button type="button" class="btn primary" [disabled]="busy()" (click)="checkOllama()">
                {{ busy() ? 'Checking…' : 'Verify Installation' }}
              </button>
              <a class="btn ghost" href="https://ollama.com/download/windows" target="_blank" rel="noopener">Download Ollama (Windows)</a>
            </div>
            @if (ollamaChecked() && !ollamaConnected()) {
              <div class="choi-wiz-warn">
                Install Ollama to enable local AI automation. After installing, run <code>ollama serve</code> and click <b>Verify Installation</b>.
              </div>
            }
          </div>

          <div class="choi-wiz-step">
            <b>Step 2 · Install Default Model (<code>qwen3:4b</code>)</b>
            <p>If <code>qwen3:4b</code> is not yet installed on your PC, run the command below or click Download Model.</p>
            <code class="choi-wiz-cmd">ollama pull qwen3:4b</code>
            <div class="choi-wiz-actions">
              <button type="button" class="btn ghost" [disabled]="busy() || !ollamaConnected() || modelInstalled()" (click)="pullModel()">
                {{ modelInstalled() ? 'Already Installed' : 'Download Model' }}
              </button>
              <button type="button" class="btn ghost" [disabled]="busy() || !ollamaConnected()" (click)="checkOllama()">Verify Model</button>
            </div>
          </div>

          <div class="choi-wiz-step">
            <b>Step 3 · Pair Choi Local AI Runtime (For Railway Cloud)</b>
            <p>Generate a secure pairing token and run <code>choi-runtime.mjs</code> on your PC to connect <code>127.0.0.1:11434</code> to Railway.</p>
            <div class="choi-wiz-actions">
              <button type="button" class="btn ghost" [disabled]="busy()" (click)="pairRuntime()">Generate Pairing Token</button>
              <button type="button" class="btn ghost" [disabled]="busy()" (click)="checkPairedDevices()">Check Runtime Status</button>
            </div>
            @if (pairingToken()) {
              <code class="choi-wiz-cmd">node ChoiLocalRuntime/choi-runtime.mjs --token {{ pairingToken() }}</code>
            }
            @if (runtimeDeviceOnline()) {
              <div class="choi-wiz-ok"><b>Local Runtime Online:</b> {{ runtimeDeviceName() }}</div>
            }
          </div>

          <div class="choi-wiz-step">
            <b>Step 4 · Test Model Response &amp; Activate</b>
            <p>AI is marked enabled only after a real response test succeeds against <code>qwen3:4b</code>.</p>
            <div class="choi-wiz-actions">
              <button type="button" class="btn primary" [disabled]="busy() || !modelInstalled()" (click)="testModel()">Test &amp; Activate AI</button>
            </div>
            @if (activated()) {
              <div class="choi-wiz-ok">
                <b>AI Successfully Enabled</b> — Connected model: <code>{{ modelName() }}</code>
                @if (lastReply()) { <div class="choi-wiz-reply">Test reply: {{ lastReply() }}</div> }
              </div>
            }
            @if (errorMsg()) {
              <div class="choi-wiz-err">{{ errorMsg() }}</div>
            }
          </div>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .choi-wiz-backdrop { position: fixed; inset: 0; background: rgba(10, 28, 56, 0.55); z-index: 1200; display: flex; align-items: center; justify-content: center; padding: 16px; }
    .choi-wiz { width: 640px; max-width: 100%; max-height: 90vh; overflow-y: auto; background: #fff; color: #0f2139; border-radius: 14px; padding: 20px; box-shadow: 0 20px 50px rgba(10,28,56,.25); }
    .choi-wiz-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; border-bottom: 1px solid #e2e9f3; padding-bottom: 12px; margin-bottom: 14px; }
    .choi-wiz-head h3 { margin: 0 0 4px; font-size: 18px; }
    .choi-wiz-head p { margin: 0; font-size: 13px; color: #64748b; }
    .choi-wiz-status { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 8px; background: #f8fafc; border: 1px solid #e2e9f3; border-radius: 10px; padding: 10px 12px; font-size: 13px; margin-bottom: 14px; }
    .choi-wiz-steps { display: flex; flex-direction: column; gap: 12px; }
    .choi-wiz-step { border: 1px solid #e2e9f3; border-radius: 10px; padding: 12px; font-size: 13px; }
    .choi-wiz-step p { margin: 4px 0 10px; color: #475569; }
    .choi-wiz-cmd { display: block; background: #0f2139; color: #e2e8f0; padding: 8px 10px; border-radius: 6px; margin-bottom: 10px; font-size: 12px; }
    .choi-wiz-actions { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .choi-wiz-warn { margin-top: 8px; padding: 8px 10px; border-radius: 6px; background: #fef3c7; color: #92400e; font-size: 12px; }
    .choi-wiz-ok { margin-top: 8px; padding: 8px 10px; border-radius: 6px; background: #dcfce7; color: #166534; font-size: 12px; }
    .choi-wiz-reply { margin-top: 4px; color: #14532d; }
    .choi-wiz-err { margin-top: 8px; padding: 8px 10px; border-radius: 6px; background: #fee2e2; color: #991b1b; font-size: 12px; }
  `]
})
export class EnableAiWizardComponent {
  @Input() voiceInputOk = false;
  @Input() voiceOutputOk = false;
  @Output() close = new EventEmitter<void>();
  @Output() statusChanged = new EventEmitter<{ connected: boolean; installed: boolean; activated: boolean }>();

  busy = signal(false);
  ollamaChecked = signal(false);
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
    this.ollamaChecked.set(true);
    try {
      // First try direct browser check to user's own local Ollama (never exposes Ollama publicly).
      const localRes = await fetch('http://127.0.0.1:11434/api/tags').catch(() => null);
      if (localRes && localRes.ok) {
        const data = await localRes.json();
        const models: string[] = (data?.models || []).map((m: any) => m.name || '');
        const hasQwen = models.some(n => n.toLowerCase().startsWith('qwen3:4b'));
        this.ollamaConnected.set(true);
        this.modelInstalled.set(hasQwen);
        this.statusChanged.emit({ connected: true, installed: hasQwen, activated: this.activated() });
        return;
      }
      // Fallback: check backend-configured Ollama (works when running locally).
      const res: any = await this.api.get('/api/models/ollama/status');
      const reachable = !!res?.reachable;
      const models: string[] = (res?.models || []).map((m: any) => m.name || '');
      const hasQwen = models.some(n => n.toLowerCase().startsWith('qwen3:4b'));
      this.ollamaConnected.set(reachable);
      this.modelInstalled.set(hasQwen);
      if (!reachable) this.errorMsg.set(res?.error || 'Ollama is not reachable on 127.0.0.1:11434.');
      this.statusChanged.emit({ connected: reachable, installed: hasQwen, activated: this.activated() });
    } catch (e: any) {
      this.ollamaConnected.set(false);
      this.modelInstalled.set(false);
      this.errorMsg.set(e?.message || 'Could not reach Ollama at http://127.0.0.1:11434.');
    } finally {
      this.busy.set(false);
    }
  }

  async pullModel() {
    this.busy.set(true);
    this.errorMsg.set('');
    try {
      const res = await fetch('http://127.0.0.1:11434/api/pull', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ name: 'qwen3:4b', stream: false })
      });
      if (!res.ok) throw new Error(await res.text());
      this.modelInstalled.set(true);
      this.statusChanged.emit({ connected: true, installed: true, activated: this.activated() });
    } catch (e: any) {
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
        this.statusChanged.emit({ connected: true, installed: hasQwen, activated: this.activated() });
      }
    } catch (e: any) {
      this.errorMsg.set(e?.message || 'Failed to check runtime devices.');
    } finally {
      this.busy.set(false);
    }
  }

  async testModel() {
    this.busy.set(true);
    this.errorMsg.set('');
    this.activated.set(false);
    try {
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
      this.activated.set(true);
      this.statusChanged.emit({ connected: true, installed: true, activated: true });
    } catch (e: any) {
      this.errorMsg.set(e?.message || 'Model response test failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
