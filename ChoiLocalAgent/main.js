import { app, BrowserWindow, ipcMain, shell } from 'electron';
import http from 'node:http';
import os from 'node:os';
import { exec, spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const BRIDGE_PORT = 41934;
const OLLAMA_URL = process.env.OLLAMA_URL || 'http://127.0.0.1:11434';
const DEFAULT_SERVER = process.env.CHOI_SERVER || 'https://choiappapi-production.up.railway.app';
const ALLOWED_ORIGINS = new Set([
  'https://choiappangular-production.up.railway.app',
  'http://localhost:4200',
  'https://localhost:4200',
  'http://127.0.0.1:4200',
  'https://127.0.0.1:4200'
]);

const configPath = path.join(app.getPath('userData'), 'choi-agent-config.json');

let state = {
  serverUrl: DEFAULT_SERVER,
  runtimeToken: '',
  paired: false,
  ollamaInstalled: false,
  ollamaRunning: false,
  qwenInstalled: false,
  qwenProgress: 0,
  pulling: false,
  cloudConnected: false,
  lastError: '',
  models: []
};

function loadConfig() {
  try {
    if (fs.existsSync(configPath)) {
      const saved = JSON.parse(fs.readFileSync(configPath, 'utf8'));
      if (saved.runtimeToken) state.runtimeToken = saved.runtimeToken;
      if (saved.serverUrl) state.serverUrl = saved.serverUrl;
      state.paired = !!state.runtimeToken;
    }
  } catch { /* ignore */ }
}

function saveConfig() {
  try {
    fs.writeFileSync(configPath, JSON.stringify({
      serverUrl: state.serverUrl,
      runtimeToken: state.runtimeToken
    }, null, 2));
  } catch { /* ignore */ }
}

function getSystemSpecs() {
  const cpus = os.cpus();
  return {
    os: `${os.platform()} ${os.release()} (${os.arch()})`,
    hostname: os.hostname(),
    cpu: cpus[0]?.model || 'Unknown CPU',
    cores: cpus.length,
    totalRamGb: +(os.totalmem() / (1024 ** 3)).toFixed(1),
    freeRamGb: +(os.freemem() / (1024 ** 3)).toFixed(1)
  };
}

function checkOllamaInstalled() {
  return new Promise(resolve => {
    exec('ollama --version', (err) => resolve(!err));
  });
}

async function refreshLocalStatus() {
  state.ollamaInstalled = await checkOllamaInstalled();
  try {
    const res = await fetch(`${OLLAMA_URL}/api/tags`);
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    state.ollamaRunning = true;
    state.models = (data.models || []).map(m => m.name);
    state.qwenInstalled = state.models.some(n => n.toLowerCase().startsWith('qwen3:4b'));
  } catch {
    state.ollamaRunning = false;
    state.models = [];
    state.qwenInstalled = false;
  }
  return { ...state, specs: getSystemSpecs() };
}

async function startOllamaService() {
  if (state.ollamaRunning) return true;
  const child = spawn('ollama', ['serve'], { detached: true, stdio: 'ignore' });
  child.unref();
  for (let i = 0; i < 10; i++) {
    await new Promise(r => setTimeout(r, 800));
    await refreshLocalStatus();
    if (state.ollamaRunning) return true;
  }
  return false;
}

async function pullQwenModel() {
  if (state.pulling || state.qwenInstalled) return;
  state.pulling = true;
  state.qwenProgress = 5;
  state.lastError = '';
  try {
    const res = await fetch(`${OLLAMA_URL}/api/pull`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: 'qwen3:4b', stream: false })
    });
    if (!res.ok) throw new Error(await res.text());
    state.qwenProgress = 100;
    await refreshLocalStatus();
  } catch (err) {
    state.lastError = err?.message || 'Failed to download qwen3:4b';
  } finally {
    state.pulling = false;
  }
}

async function sendHeartbeat() {
  if (!state.runtimeToken) { state.cloudConnected = false; return; }
  await refreshLocalStatus();
  try {
    const specs = getSystemSpecs();
    const res = await fetch(`${state.serverUrl}/api/runtime/heartbeat`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': state.runtimeToken },
      body: JSON.stringify({
        osInfo: `${specs.os} | ${specs.totalRamGb}GB RAM | ${specs.cores} cores`,
        ollamaReachable: state.ollamaRunning,
        installedModelsJson: JSON.stringify(state.models),
        defaultModel: 'qwen3:4b'
      })
    });
    state.cloudConnected = res.ok;
    if (!res.ok) state.lastError = `Cloud heartbeat HTTP ${res.status}`;
  } catch (err) {
    state.cloudConnected = false;
    state.lastError = err?.message || 'Cloud connection error';
  }
}

async function pollTasksLoop() {
  while (true) {
    if (state.runtimeToken && state.ollamaRunning) {
      try {
        const res = await fetch(`${state.serverUrl}/api/runtime/tasks/next`, {
          headers: { 'X-Choi-Runtime-Token': state.runtimeToken }
        });
        if (res.status === 200) {
          const task = await res.json();
          const t0 = Date.now();
          try {
            const oRes = await fetch(`${OLLAMA_URL}/api/chat`, {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: task.requestJson
            });
            const body = await oRes.text();
            await fetch(`${state.serverUrl}/api/runtime/tasks/${task.taskId}/complete`, {
              method: 'POST',
              headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': state.runtimeToken },
              body: JSON.stringify({
                status: oRes.ok ? 'Success' : 'Failed',
                responseJson: oRes.ok ? body : null,
                errorMessage: oRes.ok ? null : `Ollama ${oRes.status}: ${body.slice(0, 300)}`,
                durationMs: Date.now() - t0
              })
            });
          } catch (err) {
            await fetch(`${state.serverUrl}/api/runtime/tasks/${task.taskId}/complete`, {
              method: 'POST',
              headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': state.runtimeToken },
              body: JSON.stringify({
                status: 'Failed',
                responseJson: null,
                errorMessage: err?.message || 'Ollama execution error',
                durationMs: Date.now() - t0
              })
            });
          }
          continue;
        }
      } catch { /* retry on next tick */ }
    }
    await new Promise(r => setTimeout(r, 1500));
  }
}

function startLocalBridge() {
  const srv = http.createServer(async (req, res) => {
    const origin = req.headers.origin || '';
    if (ALLOWED_ORIGINS.has(origin)) {
      res.setHeader('Access-Control-Allow-Origin', origin);
      res.setHeader('Access-Control-Allow-Private-Network', 'true');
    }
    res.setHeader('Access-Control-Allow-Methods', 'GET, POST, OPTIONS');
    res.setHeader('Access-Control-Allow-Headers', 'Content-Type');
    if (req.method === 'OPTIONS') { res.writeHead(204); res.end(); return; }

    let body = '';
    req.on('data', chunk => { body += chunk; });
    req.on('end', async () => {
      try {
        if (req.url === '/status' && req.method === 'GET') {
          const st = await refreshLocalStatus();
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ agentVersion: '1.0.0', ...st, runtimeToken: undefined }));
          return;
        }
        if (req.url === '/pair' && req.method === 'POST') {
          const data = JSON.parse(body || '{}');
          if (!data.runtimeToken) { res.writeHead(400); res.end('Missing runtimeToken'); return; }
          state.runtimeToken = data.runtimeToken;
          if (data.serverUrl) state.serverUrl = data.serverUrl.replace(/\/$/, '');
          state.paired = true;
          saveConfig();
          await sendHeartbeat();
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ paired: true, cloudConnected: state.cloudConnected }));
          return;
        }
        if (req.url === '/start-ollama' && req.method === 'POST') {
          const ok = await startOllamaService();
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ started: ok, ...(await refreshLocalStatus()), runtimeToken: undefined }));
          return;
        }
        if (req.url === '/pull-qwen' && req.method === 'POST') {
          pullQwenModel(); // async background pull
          res.writeHead(202, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ pulling: true }));
          return;
        }
        if (req.url === '/disconnect' && req.method === 'POST') {
          state.runtimeToken = '';
          state.paired = false;
          state.cloudConnected = false;
          saveConfig();
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end(JSON.stringify({ disconnected: true }));
          return;
        }
        res.writeHead(404); res.end('Not found');
      } catch (e) {
        res.writeHead(500, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ error: e?.message || 'Bridge error' }));
      }
    });
  });
  srv.listen(BRIDGE_PORT, '127.0.0.1');
}

let mainWindow = null;
function createWindow() {
  mainWindow = new BrowserWindow({
    width: 560,
    height: 520,
    title: 'Choi Local AI Agent',
    webPreferences: { nodeIntegration: true, contextIsolation: false }
  });
  mainWindow.loadFile('index.html');
}

ipcMain.handle('get-status', async () => {
  const st = await refreshLocalStatus();
  return { ...st, runtimeToken: undefined };
});
ipcMain.handle('start-ollama', () => startOllamaService());
ipcMain.handle('pull-qwen', () => pullQwenModel());
ipcMain.handle('open-ollama-download', () => shell.openExternal('https://ollama.com/download/windows'));
ipcMain.handle('disconnect', () => {
  state.runtimeToken = ''; state.paired = false; state.cloudConnected = false; saveConfig(); return true;
});

app.whenReady().then(async () => {
  loadConfig();
  startLocalBridge();
  createWindow();
  await sendHeartbeat();
  setInterval(sendHeartbeat, 15000);
  pollTasksLoop();
});

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') app.quit();
});
