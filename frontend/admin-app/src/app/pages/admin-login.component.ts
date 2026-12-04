import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AdminAuthService } from '../core/admin-auth.service';
import { AdminThemeService } from '../core/theme.service';

@Component({
  selector: 'app-admin-login',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div style="min-height:100vh;display:grid;place-items:center;padding:1.5rem">
      <section class="card" style="width:100%;max-width:440px;padding:1.75rem">
        <div class="between" style="margin-bottom:0.75rem">
          <div class="row">
            <div style="width:36px;height:36px;border-radius:10px;background:linear-gradient(135deg,#8b5cf6,#6d28d9);color:#fff;display:grid;place-items:center">🛡</div>
            <h1 style="margin:0;font-size:1.35rem">ChessBank Admin</h1>
          </div>
          <button type="button" class="sm" (click)="theme.toggle()">{{ theme.theme() === 'dark' ? '☀' : '☾' }}</button>
        </div>
        <p class="muted" style="margin-top:0">Role-protected control plane for users, liquidity, KYC, support chats, chess &amp; audit logs.</p>
        <div class="alert error" role="alert" *ngIf="error()">{{ error() }}</div>
        <form (ngSubmit)="submit()">
          <div class="field">
            <label for="adm-u">Admin Username / Email</label>
            <input id="adm-u" name="usernameOrEmail" [(ngModel)]="form.usernameOrEmail"
                   [placeholder]="envPrefix === 'prod' ? 'Admin username or email' : demoAdmin + ' or email@chessbank.local'"
                   autocomplete="username" autocorrect="off" autocapitalize="none" spellcheck="false" required>
          </div>
          <div class="field">
            <label for="adm-p">Password</label>
            <input id="adm-p" name="password" type="password" [(ngModel)]="form.password" autocomplete="current-password" required>
          </div>
          <button type="submit" class="primary" style="width:100%">Sign In as Administrator</button>
          <div *ngIf="envPrefix !== 'prod'" style="margin-top:1.15rem;padding-top:0.85rem;border-top:1px dashed var(--border-strong)">
            <button type="button" class="sm" style="width:100%" (click)="fillDemo()">Quick-fill {{ demoAdmin }} / password</button>
          </div>
        </form>
      </section>
    </div>
  `
})
export class AdminLoginComponent {
  private readonly auth = inject(AdminAuthService);
  private readonly router = inject(Router);
  readonly theme = inject(AdminThemeService);
  readonly envPrefix = this.detectEnvPrefix();
  readonly demoAdmin = `${this.envPrefix}admin`;
  readonly error = signal<string | null>(null);
  form = { usernameOrEmail: '', password: '' };

  fillDemo() { this.form = { usernameOrEmail: this.demoAdmin, password: 'password' }; }

  private detectEnvPrefix(): 'local' | 'dev' | 'prod' {
    const host = (typeof window !== 'undefined' ? window.location.hostname : '').toLowerCase();
    if (!host || host === 'localhost' || host === '127.0.0.1' || host.endsWith('.local')) {
      return 'local';
    }
    if (host.startsWith('dev') || host.includes('-dev') || host.includes('.dev.')) {
      return 'dev';
    }
    return 'prod';
  }

  submit() {
    this.error.set(null);
    this.auth.login(this.form.usernameOrEmail, this.form.password).subscribe({
      next: () => this.router.navigateByUrl('/dashboard'),
      error: e => this.error.set(e?.message || e.error?.error || 'Admin login failed')
    });
  }
}
