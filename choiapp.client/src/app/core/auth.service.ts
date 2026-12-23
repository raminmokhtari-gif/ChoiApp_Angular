import { Injectable, signal } from '@angular/core';
import { ApiService } from './api.service';

export interface AuthUser {
  id: string;
  username: string;
  displayName: string;
  email?: string | null;
  roles: string[];
}

export interface RegisterRequest {
  fullName: string;
  companyName: string;
  email: string;
  username: string;
  password: string;
}

interface AuthResponse {
  token: string;
  user: AuthUser;
  permissions: string[];
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  readonly user = signal<AuthUser | null>(null);
  readonly permissions = signal<string[]>([]);
  readonly ready = signal(false);
  /** One-time message for the login page, such as an OAuth error. */
  readonly notice = signal('');

  constructor(private api: ApiService) {}

  async login(username: string, password: string, remember: boolean): Promise<void> {
    const res = await this.api.post<AuthResponse>('/api/auth/login', { username, password });
    this.applySession(res, remember);
  }

  async register(req: RegisterRequest): Promise<void> {
    const res = await this.api.post<AuthResponse>('/api/auth/register', req);
    this.applySession(res, true);
  }

  /** Exchange the short-lived one-time code from an OAuth callback for a session. */
  async completeOAuth(code: string): Promise<void> {
    const res = await this.api.post<AuthResponse>('/api/auth/oauth/exchange', { code });
    this.applySession(res, true);
  }

  oauthErrorMessage(code: string): string {
    switch (code) {
      case 'google_not_configured':
        return 'Google sign-in is not set up yet. Add the Google client ID and secret on the server, then try again.';
      case 'microsoft_not_configured':
        return 'Microsoft sign-in is not set up yet. Add the Microsoft client ID and secret on the server, then try again.';
      case 'oauth_cancelled':
        return 'Sign-in was cancelled.';
      case 'oauth_email_unverified':
        return 'This email address is not verified with the provider. Sign in was stopped. Use your username and password instead.';
      case 'oauth_email_missing':
        return 'The provider did not share an email address for this account. Use your username and password instead.';
      case 'oauth_account_disabled':
        return 'This account is disabled. Contact your administrator.';
      case 'oauth_provider':
        return 'This sign-in provider is not supported.';
      default:
        return 'Social sign-in could not be completed. Try again or use your username and password.';
    }
  }

  async restore(): Promise<boolean> {
    if (!this.api.getToken()) { this.ready.set(true); return false; }
    try {
      const res = await this.api.get<{ user: AuthUser; permissions: string[] }>('/api/auth/me');
      this.user.set(res.user);
      this.permissions.set(res.permissions);
      this.ready.set(true);
      return true;
    } catch {
      this.api.setToken(null);
      this.user.set(null);
      this.permissions.set([]);
      this.ready.set(true);
      return false;
    }
  }

  logout() {
    this.api.setToken(null);
    this.user.set(null);
    this.permissions.set([]);
    this.notice.set('');
  }

  can(perm: string): boolean {
    return this.permissions().includes(perm);
  }

  initials(): string {
    const name = this.user()?.displayName || this.user()?.username || 'U';
    return name.split(/\s+/).map(w => w[0]).join('').slice(0, 2).toUpperCase();
  }

  private applySession(res: AuthResponse, remember: boolean) {
    this.api.setToken(res.token, remember);
    this.user.set(res.user);
    this.permissions.set(res.permissions);
    this.notice.set('');
    this.ready.set(true);
  }
}
