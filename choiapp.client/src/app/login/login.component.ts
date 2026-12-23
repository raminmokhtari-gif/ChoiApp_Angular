import { Component, EventEmitter, HostListener, Output, signal } from '@angular/core';
import { AuthService } from '../core/auth.service';
import { EarthGlobeComponent } from './earth-globe.component';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [EarthGlobeComponent],
  templateUrl: './login.component.html'
})
export class LoginComponent {
  @Output() back = new EventEmitter<void>();
  @Output() signUp = new EventEmitter<void>();
  @Output() signedIn = new EventEmitter<void>();

  username = signal('');
  password = signal('');
  remember = signal(true);
  showPw = signal(false);
  error = signal('');
  info = signal('');
  busy = signal(false);
  oauthBusy = signal('');

  constructor(private auth: AuthService) {
    const notice = this.auth.notice();
    if (notice) {
      this.error.set(notice);
      this.auth.notice.set('');
    }
  }

  setUsername(e: Event) { this.username.set((e.target as HTMLInputElement).value); }
  setPassword(e: Event) { this.password.set((e.target as HTMLInputElement).value); }
  setRemember(e: Event) { this.remember.set((e.target as HTMLInputElement).checked); }
  togglePw() { this.showPw.update(v => !v); }

  oauth(provider: 'google' | 'microsoft') {
    this.error.set('');
    this.info.set('');
    this.oauthBusy.set(provider);
    window.location.href = `/api/auth/oauth/${provider}/start`;
  }

  @HostListener('window:pageshow')
  resetOAuth() {
    this.oauthBusy.set('');
  }

  forgot() {
    this.error.set('');
    this.info.set('Password resets are handled by your administrator. Ask your administrator to set a new password for your account.');
  }

  async submit(e: Event) {
    e.preventDefault();
    const u = this.username().trim();
    const p = this.password();
    this.error.set('');
    this.info.set('');
    if (!u || !p) { this.error.set('Enter your username and password.'); return; }
    this.busy.set(true);
    try {
      await this.auth.login(u, p, this.remember());
      this.password.set('');
      this.signedIn.emit();
    } catch (err: any) {
      this.error.set(err?.message || 'Sign in failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
