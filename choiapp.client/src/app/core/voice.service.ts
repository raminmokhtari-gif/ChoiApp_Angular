import { Injectable, signal } from '@angular/core';
import { ApiService } from './api.service';

export interface VoiceAskResult {
  sessionId: string;
  conversationId: string;
  heard: string;
  reply: string;
  agentId?: string | null;
  model?: string;
  message?: string;
  ttsConfigured?: boolean;
}

@Injectable({ providedIn: 'root' })
export class VoiceService {
  readonly status = signal<'idle' | 'recording' | 'transcribing' | 'speaking'>('idle');
  private serverStt = signal(false);
  private serverTts = signal(false);
  private recorder: MediaRecorder | null = null;
  private stream: MediaStream | null = null;
  private chunks: BlobPart[] = [];
  private recognition: any = null;
  private browserTranscript = '';
  private browserError = '';
  private utterance: SpeechSynthesisUtterance | null = null;
  private audio: HTMLAudioElement | null = null;
  private audioUrl: string | null = null;

  constructor(private api: ApiService) {}

  setServerConfig(sttConfigured: boolean, ttsConfigured: boolean) {
    this.serverStt.set(!!sttConfigured);
    this.serverTts.set(!!ttsConfigured);
  }

  get supported(): boolean {
    return typeof navigator !== 'undefined' && !!navigator.mediaDevices?.getUserMedia && typeof MediaRecorder !== 'undefined';
  }

  get browserSttSupported(): boolean {
    if (typeof window === 'undefined') return false;
    const w = window as any;
    return !!(w.SpeechRecognition || w.webkitSpeechRecognition);
  }

  get browserTtsSupported(): boolean {
    return typeof window !== 'undefined' && typeof window.speechSynthesis !== 'undefined' && typeof SpeechSynthesisUtterance !== 'undefined';
  }

  get sttAvailable(): boolean {
    return this.serverStt() || this.browserSttSupported;
  }

  get ttsAvailable(): boolean {
    return this.serverTts() || this.browserTtsSupported;
  }

  usesBrowserStt(): boolean {
    return !this.serverStt() && this.browserSttSupported;
  }

  async startRecording(): Promise<void> {
    if (this.status() === 'speaking') this.stopSpeaking();
    if (!this.serverStt() && this.browserSttSupported) {
      const w = window as any;
      const Ctor = w.SpeechRecognition || w.webkitSpeechRecognition;
      try {
        const rec = new Ctor();
        rec.lang = 'en-US';
        rec.interimResults = true;
        rec.continuous = true;
        this.browserTranscript = '';
        this.browserError = '';
        rec.onresult = (e: any) => {
          let text = '';
          for (let i = 0; i < e.results.length; i++) text += e.results[i][0].transcript + ' ';
          this.browserTranscript = text.trim();
        };
        rec.onerror = (e: any) => {
          const code = e?.error || '';
          this.browserError = code === 'not-allowed' || code === 'service-not-allowed'
            ? 'Microphone permission was denied for speech input.'
            : code === 'no-speech'
              ? 'No speech was detected. Try again.'
              : code === 'network'
                ? 'Browser speech input needs a network connection.'
                : (code ? `Speech input failed (${code}).` : 'Speech input failed.');
        };
        this.recognition = rec;
        rec.start();
        this.status.set('recording');
        return;
      } catch (e: any) {
        this.recognition = null;
        this.status.set('idle');
        throw new Error(e?.message || 'Speech input could not start.');
      }
    }
    if (!this.supported) throw new Error('This browser does not support microphone recording.');
    const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    this.stream = stream;
    this.chunks = [];
    const mime = ['audio/webm;codecs=opus', 'audio/webm', 'audio/mp4'].find(m => MediaRecorder.isTypeSupported(m)) || '';
    const recorder = mime ? new MediaRecorder(stream, { mimeType: mime }) : new MediaRecorder(stream);
    this.recorder = recorder;
    recorder.ondataavailable = (e) => { if (e.data && e.data.size > 0) this.chunks.push(e.data); };
    recorder.start();
    this.status.set('recording');
  }

  async stopBrowserRecording(): Promise<string> {
    const rec = this.recognition;
    this.recognition = null;
    if (rec) {
      await new Promise<void>((resolve) => {
        let done = false;
        const finish = () => { if (!done) { done = true; resolve(); } };
        rec.onend = finish;
        try { rec.stop(); } catch { finish(); }
        setTimeout(finish, 1000);
      });
    }
    const text = this.browserTranscript.trim();
    this.browserTranscript = '';
    this.status.set('idle');
    if (this.browserError) {
      const err = this.browserError;
      this.browserError = '';
      throw new Error(err);
    }
    return text;
  }

  async stopAndAsk(agentId: string | null, conversationId: string | null): Promise<VoiceAskResult> {
    const recorder = this.recorder;
    if (!recorder) throw new Error('No recording is in progress.');
    const blob = await new Promise<Blob>((resolve) => {
      recorder.onstop = () => resolve(new Blob(this.chunks, { type: recorder.mimeType || 'audio/webm' }));
      recorder.stop();
    });
    this.releaseStream();
    this.recorder = null;
    this.status.set('transcribing');
    try {
      const form = new FormData();
      const ext = blob.type.includes('mp4') ? 'mp4' : 'webm';
      form.append('file', blob, `speech.${ext}`);
      if (agentId) form.append('agentId', agentId);
      if (conversationId) form.append('conversationId', conversationId);
      const result = await this.api.postForm<VoiceAskResult>('/api/voice/ask', form);
      this.status.set('idle');
      return result;
    } catch (e) {
      this.status.set('idle');
      throw e;
    }
  }

  cancelRecording() {
    try { this.recorder?.stop(); } catch { /* ignore */ }
    this.recorder = null;
    if (this.recognition) {
      try { this.recognition.onend = null; this.recognition.abort(); } catch { /* ignore */ }
      this.recognition = null;
    }
    this.browserTranscript = '';
    this.browserError = '';
    this.releaseStream();
    this.status.set('idle');
  }

  private releaseStream() {
    this.stream?.getTracks().forEach(t => t.stop());
    this.stream = null;
  }

  private pickBrowserVoice(agentCode: string): { voice: SpeechSynthesisVoice | null; hash: number } {
    let voices: SpeechSynthesisVoice[] = [];
    try { voices = window.speechSynthesis.getVoices().filter(v => (v.lang || '').toLowerCase().startsWith('en')); } catch { voices = []; }
    let hash = 0;
    for (let i = 0; i < agentCode.length; i++) hash = (hash * 31 + agentCode.charCodeAt(i)) % 997;
    return { voice: voices.length ? voices[hash % voices.length] : null, hash };
  }

  async speak(text: string, agentId: string | null, agentCode?: string | null): Promise<boolean> {
    if (!text.trim()) return false;
    this.stopSpeaking();
    const code = (agentCode || agentId || 'assistant').toString();
    const spoken = text.length > 4000 ? text.slice(0, 4000) : text;

    if (!this.serverTts()) {
      if (!this.browserTtsSupported) throw new Error('Spoken replies are not available in this browser.');
      try { window.speechSynthesis.getVoices(); } catch { /* ignore */ }
      const { voice, hash } = this.pickBrowserVoice(code);
      const u = new SpeechSynthesisUtterance(spoken);
      if (voice) { u.voice = voice; u.lang = voice.lang; } else { u.lang = 'en-US'; }
      u.pitch = 0.85 + (hash % 5) * 0.08;
      u.rate = 1;
      this.utterance = u;
      this.status.set('speaking');
      u.onend = () => { if (this.utterance === u) { this.utterance = null; this.status.set('idle'); } };
      u.onerror = () => { if (this.utterance === u) { this.utterance = null; this.status.set('idle'); } };
      window.speechSynthesis.speak(u);
      return true;
    }

    this.status.set('speaking');
    try {
      const blob = await this.api.postBlob('/api/voice/speak', { text, agentId });
      this.stopSpeaking();
      const url = URL.createObjectURL(blob);
      this.audioUrl = url;
      const audio = new Audio(url);
      this.audio = audio;
      this.status.set('speaking');
      audio.onended = () => { if (this.audio === audio) { this.status.set('idle'); this.cleanupAudio(); } };
      audio.onerror = () => { if (this.audio === audio) { this.status.set('idle'); this.cleanupAudio(); } };
      await audio.play();
      return true;
    } catch (e) {
      this.status.set('idle');
      throw e;
    }
  }

  stopSpeaking() {
    if (this.utterance && this.browserTtsSupported) {
      this.utterance = null;
      try { window.speechSynthesis.cancel(); } catch { /* ignore */ }
    }
    if (this.audio) {
      try { this.audio.pause(); this.audio.currentTime = 0; } catch { /* ignore */ }
      this.audio = null;
    }
    this.cleanupAudio();
    if (this.status() === 'speaking') this.status.set('idle');
  }

  private cleanupAudio() {
    if (this.audioUrl) { try { URL.revokeObjectURL(this.audioUrl); } catch { /* ignore */ } this.audioUrl = null; }
  }
}
