// Choi Local AI Runtime (Zero-dependency Node.js 18+ outbound bridge)
// Connects your local Ollama (http://127.0.0.1:11434) securely to Choi Railway Backend.
// Usage:
//   node choi-runtime.mjs --token <RUNTIME_TOKEN> [--server https://choiappapi-production.up.railway.app]

import os from 'node:os';

const args = process.argv.slice(2);
function arg(name, fallback) {
  const idx = args.indexOf(`--${name}`);
  return idx >= 0 && args[idx + 1] ? args[idx + 1] : fallback;
}

const server = (arg('server', process.env.CHOI_SERVER || 'https://choiappapi-production.up.railway.app')).replace(/\/$/, '');
const token = arg('token', process.env.CHOI_RUNTIME_TOKEN || '');
const ollama = (arg('ollama', process.env.OLLAMA_URL || 'http://127.0.0.1:11434')).replace(/\/$/, '');

if (!token) {
  console.error('Missing --token <RUNTIME_TOKEN>. Pair your PC in Choi -> Enable AI first.');
  process.exit(1);
}

const osInfo = `${os.platform()} ${os.release()} (${os.arch()})`;

async function checkOllama() {
  try {
    const res = await fetch(`${ollama}/api/tags`);
    if (!res.ok) return { reachable: false, models: [] };
    const data = await res.json();
    const models = (data.models || []).map(m => m.name);
    return { reachable: true, models };
  } catch {
    return { reachable: false, models: [] };
  }
}

async function sendHeartbeat() {
  const st = await checkOllama();
  const res = await fetch(`${server}/api/runtime/heartbeat`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': token },
    body: JSON.stringify({
      osInfo,
      ollamaReachable: st.reachable,
      installedModelsJson: JSON.stringify(st.models),
      defaultModel: 'qwen3:4b'
    })
  });
  if (!res.ok) {
    console.error(`[heartbeat] ${res.status} ${await res.text()}`);
  } else {
    console.log(`[heartbeat] ok | ollama=${st.reachable ? 'online' : 'offline'} | models=${st.models.join(', ') || 'none'}`);
  }
}

async function pollTask() {
  try {
    const res = await fetch(`${server}/api/runtime/tasks/next`, {
      headers: { 'X-Choi-Runtime-Token': token }
    });
    if (res.status === 204) return false;
    if (!res.ok) {
      console.error(`[poll] ${res.status} ${await res.text()}`);
      return false;
    }
    const task = await res.json();
    console.log(`[task] running ${task.taskId} (${task.model})`);
    const t0 = Date.now();
    try {
      const oRes = await fetch(`${ollama}/api/chat`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: task.requestJson
      });
      const body = await oRes.text();
      await fetch(`${server}/api/runtime/tasks/${task.taskId}/complete`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': token },
        body: JSON.stringify({
          status: oRes.ok ? 'Success' : 'Failed',
          responseJson: oRes.ok ? body : null,
          errorMessage: oRes.ok ? null : `Ollama ${oRes.status}: ${body.slice(0, 300)}`,
          durationMs: Date.now() - t0
        })
      });
      console.log(`[task] completed ${task.taskId} in ${Date.now() - t0}ms`);
    } catch (err) {
      await fetch(`${server}/api/runtime/tasks/${task.taskId}/complete`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Choi-Runtime-Token': token },
        body: JSON.stringify({
          status: 'Failed',
          responseJson: null,
          errorMessage: err?.message || 'Local Ollama request failed',
          durationMs: Date.now() - t0
        })
      });
    }
    return true;
  } catch (err) {
    console.error(`[poll] error: ${err?.message}`);
    return false;
  }
}

console.log(`Choi Local AI Runtime starting...\n  Server: ${server}\n  Ollama: ${ollama}\n  OS: ${osInfo}`);
await sendHeartbeat();
setInterval(sendHeartbeat, 15000);

while (true) {
  const ran = await pollTask();
  await new Promise(r => setTimeout(r, ran ? 200 : 1500));
}
