import { Component, EventEmitter, Output, signal } from '@angular/core';
import { AuthService } from '../core/auth.service';

type Field = 'fullName' | 'companyName' | 'email' | 'username' | 'password' | 'confirm';

@Component({
  selector: 'app-register',
  standalone: true,
  templateUrl: './register.component.html'
})
export class RegisterComponent {
  @Output() back = new EventEmitter<void>();
  @Output() home = new EventEmitter<void>();
  @Output() signedIn = new EventEmitter<void>();

  fullName = signal('');
  companyName = signal('');
  email = signal('');
  username = signal('');
  password = signal('');
  confirm = signal('');
  showPw = signal(false);
  showConfirm = signal(false);
  error = signal('');
  busy = signal(false);

  constructor(private auth: AuthService) {}

  set(field: Field, e: Event) {
    const v = (e.target as HTMLInputElement).value;
    switch (field) {
      case 'fullName': this.fullName.set(v); break;
      case 'companyName': this.companyName.set(v); break;
      case 'email': this.email.set(v); break;
      case 'username': this.username.set(v); break;
      case 'password': this.password.set(v); break;
      case 'confirm': this.confirm.set(v); break;
    }
  }

  togglePw() { this.showPw.update(v => !v); }
  toggleConfirm() { this.showConfirm.update(v => !v); }

  async submit(e: Event) {
    e.preventDefault();
    const fullName = this.fullName().trim();
    const companyName = this.companyName().trim();
    const email = this.email().trim();
    const username = this.username().trim();
    const password = this.password();

    this.error.set('');
    if (fullName.length < 2) { this.error.set('Enter your full name.'); return; }
    if (companyName.length < 2) { this.error.set('Enter your company name.'); return; }
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email)) { this.error.set('Enter a valid email address.'); return; }
    if (!/^[A-Za-z0-9][A-Za-z0-9._-]{2,39}$/.test(username)) {
      this.error.set('Username must be 3 to 40 characters. Use letters, numbers, dots, dashes or underscores.');
      return;
    }
    if (password.length < 10) { this.error.set('The password must have at least 10 characters.'); return; }
    if (password !== this.confirm()) { this.error.set('The passwords do not match.'); return; }

    this.busy.set(true);
    try {
      await this.auth.register({ fullName, companyName, email, username, password });
      this.password.set('');
      this.confirm.set('');
      this.signedIn.emit();
    } catch (err: any) {
      this.error.set(err?.message || 'Sign up failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
