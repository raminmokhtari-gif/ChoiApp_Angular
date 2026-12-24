import { Injectable } from '@angular/core';

export class ApiError extends Error {
  status: number;
  code?: string;
  constructor(message: string, status: number, code?: string) {
    super(message);
    this.status = status;
    this.code = code;
  }
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private token: string | null = null;

  constructor() {
    try { this.token = localStorage.getItem('choi_token') || sessionStorage.getItem('choi_token'); } catch { this.token = null; }
  }

  setToken(token: string | null, remember = true) {
    this.token = token;
    try {
      localStorage.removeItem('choi_token');
      sessionStorage.removeItem('choi_token');
      if (token) (remember ? localStorage : sessionStorage).setItem('choi_token', token);
    } catch { /* storage may be disabled */ }
  }

  getToken() { return this.token; }

  private async handle<T>(resp: Response): Promise<T> {
    const text = await resp.text();
    let body: any = null;
    if (text) { try { body = JSON.parse(text); } catch { body = text; } }
    if (!resp.ok) {
      const msg = (body && typeof body === 'object' && (body.error || body.message || body.title)) || `Request failed (${resp.status})`;
      if (resp.status === 401 && this.token) {
        window.dispatchEvent(new CustomEvent('choi:unauthorized'));
      }
      throw new ApiError(String(msg), resp.status, body?.code);
    }
    return body as T;
  }

  private headers(json: boolean): Record<string, string> {
    const h: Record<string, string> = {};
    if (json) h['Content-Type'] = 'application/json';
    if (this.token) h['Authorization'] = `Bearer ${this.token}`;
    return h;
  }

  private resolveUrl(url: string): string {
    if (url.startsWith('http://') || url.startsWith('https://')) return url;
    if (typeof window !== 'undefined' && window.location.hostname === 'choiappangular-production.up.railway.app') {
      return `https://choiappapi-production.up.railway.app${url.startsWith('/') ? '' : '/'}${url}`;
    }
    return url;
  }

  async get<T>(url: string): Promise<T> {
    const resp = await fetch(this.resolveUrl(url), { headers: this.headers(false) });
    return this.handle<T>(resp);
  }

  async post<T>(url: string, body?: unknown): Promise<T> {
    const resp = await fetch(this.resolveUrl(url), { method: 'POST', headers: this.headers(true), body: JSON.stringify(body ?? {}) });
    return this.handle<T>(resp);
  }

  async put<T>(url: string, body?: unknown): Promise<T> {
    const resp = await fetch(this.resolveUrl(url), { method: 'PUT', headers: this.headers(true), body: JSON.stringify(body ?? {}) });
    return this.handle<T>(resp);
  }

  async del<T>(url: string): Promise<T> {
    const resp = await fetch(this.resolveUrl(url), { method: 'DELETE', headers: this.headers(false) });
    return this.handle<T>(resp);
  }

  async postForm<T>(url: string, form: FormData): Promise<T> {
    const resp = await fetch(this.resolveUrl(url), { method: 'POST', headers: this.headers(false), body: form });
    return this.handle<T>(resp);
  }

  async postBlob(url: string, body: unknown): Promise<Blob> {
    const resp = await fetch(this.resolveUrl(url), { method: 'POST', headers: this.headers(true), body: JSON.stringify(body ?? {}) });
    if (!resp.ok) {
      let msg = `Request failed (${resp.status})`;
      try { const j = await resp.json(); msg = j.error || msg; } catch { /* ignore */ }
      throw new ApiError(msg, resp.status);
    }
    return resp.blob();
  }
}
