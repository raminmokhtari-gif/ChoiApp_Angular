import { Component, signal } from '@angular/core';
import { AuthService } from './core/auth.service';
import { LandingComponent } from './landing/landing.component';
import { LoginComponent } from './login/login.component';
import { RegisterComponent } from './register/register.component';
import { DashboardComponent } from './dashboard/dashboard.component';

type View = 'landing' | 'login' | 'register' | 'dashboard';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [LandingComponent, LoginComponent, RegisterComponent, DashboardComponent],
  templateUrl: './app.html'
})
export class AppComponent {
  view = signal<View>('landing');

  constructor(public auth: AuthService) {
    window.addEventListener('choi:unauthorized', () => {
      this.auth.logout();
      this.view.set('login');
    });
    this.auth.restore().then(async ok => {
      if (ok) { this.view.set('dashboard'); return; }
      await this.handleAuthRedirect();
    });
  }

  go(view: View) {
    if (view === 'dashboard' && !this.auth.user()) {
      this.view.set('login');
      return;
    }
    this.view.set(view);
  }

  onSignedIn() {
    this.view.set('dashboard');
  }

  onSignedOut() {
    this.auth.logout();
    this.view.set('landing');
  }

  /** Handles the redirect back from a social sign-in or a social sign-in error. */
  private async handleAuthRedirect() {
    const params = new URLSearchParams(window.location.search);
    const code = params.get('oauth_code');
    const err = params.get('oauth_error');
    if (!code && !err) return;
    window.history.replaceState({}, '', window.location.pathname);

    if (err) {
      this.auth.notice.set(this.auth.oauthErrorMessage(err));
      this.view.set('login');
      return;
    }
    try {
      await this.auth.completeOAuth(code!);
      this.view.set('dashboard');
    } catch (e: any) {
      this.auth.notice.set(e?.message || this.auth.oauthErrorMessage('oauth_failed'));
      this.view.set('login');
    }
  }
}
