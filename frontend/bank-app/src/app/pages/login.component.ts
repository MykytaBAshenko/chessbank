import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { ThemeService } from '../core/theme.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="auth-shell">
      <!-- Left Editorial Showcase -->
      <aside class="showcase">
        <div class="between">
          <div class="brand">
            <div class="crest">♞</div>
            <strong style="font-size:1.25rem;letter-spacing:-0.02em">ChessBank</strong>
          </div>
          <button type="button" class="sm" (click)="theme.toggle()">
            {{ theme.theme() === 'dark' ? '☀ Light' : '☾ Dark' }}
          </button>
        </div>

        <div class="hero-copy">
          <span class="badge warn" style="margin-bottom:1rem">PRIVATE VAULTS × GRANDMASTER ARENA</span>
          <h1 style="font-size:clamp(2rem,3.6vw,2.85rem);line-height:1.12;margin-bottom:1rem">
            Bank in USD &amp; EUR.<br>
            Wager on Every Move.
          </h1>
          <p class="muted" style="font-size:1.05rem;max-width:46ch">
            Event-driven dual-currency banking, instant peer transfers, real-time SignalR tables, and AI-verified KYC — engineered in microservices.
          </p>

          <div class="feature-grid">
            <div class="feat">
              <strong>⚡ Live Escrow &amp; Payouts</strong>
              <span>Stakes lock atomically and settle automatically on checkmate, resignation, or draw.</span>
            </div>
            <div class="feat">
              <strong>🔒 Dual-Currency Vaults</strong>
              <span>Real-time USD &amp; EUR balances, money requests, and instant cheatcodes.</span>
            </div>
            <div class="feat">
              <strong>💬 Friends &amp; Table Chat</strong>
              <span>Presence indicators, private DMs, and live chess room messaging.</span>
            </div>
          </div>
        </div>
      </aside>

      <!-- Right Auth Card -->
      <section class="auth-panel">
        <div class="card auth-card">
          <div class="between" style="margin-bottom:1.25rem">
            <div>
              <h2 style="margin:0;font-size:1.45rem">{{ mode() === 'login' ? 'Welcome back' : 'Open your vault' }}</h2>
              <p class="muted" style="margin:0.2rem 0 0;font-size:0.88rem">
                {{ mode() === 'login' ? 'Sign in to access your wallets and chess tables.' : 'Create an account with instant USD & EUR wallets.' }}
              </p>
            </div>
            <div class="tabs" role="tablist" aria-label="Authentication mode">
              <button type="button" [class.active]="mode() === 'login'" (click)="mode.set('login')">Sign In</button>
              <button type="button" [class.active]="mode() === 'register'" (click)="mode.set('register')">Register</button>
            </div>
          </div>

          <div class="alert error" role="alert" *ngIf="error()">{{ error() }}</div>

          <form *ngIf="mode() === 'login'" (ngSubmit)="submitLogin()" method="post">
            <div class="field">
              <label for="login-id">Username or Email</label>
              <input id="login-id" name="usernameOrEmail" [(ngModel)]="loginForm.usernameOrEmail"
                     autocomplete="username" autocorrect="off" autocapitalize="none" spellcheck="false"
                     [placeholder]="envPrefix === 'prod' ? 'Username or email' : demoUser1 + ' or email@chessbank.local'" required>
            </div>
            <div class="field">
              <label for="login-pw">Password</label>
              <div class="row">
                <input id="login-pw" name="password" [type]="showPw() ? 'text' : 'password'"
                       [(ngModel)]="loginForm.password" autocomplete="current-password"
                       placeholder="Enter password" required style="flex:1">
                <button type="button" class="sm" [attr.aria-pressed]="showPw()" (click)="showPw.set(!showPw())">
                  {{ showPw() ? 'Hide' : 'Show' }}
                </button>
              </div>
            </div>
            <button type="submit" class="btn-gold" [disabled]="busy()" style="width:100%;margin-top:0.25rem">
              {{ busy() ? 'Signing in...' : 'Sign In to ChessBank' }}
            </button>

            <div class="demo-personas" *ngIf="envPrefix !== 'prod'">
              <div class="muted" style="font-size:0.8rem;margin-bottom:0.55rem">
                One-click {{ envPrefix }} demo accounts (password: <code class="mono">password</code>):
              </div>
              <div class="grid-2" style="gap:0.6rem">
                <button type="button" class="persona" (click)="fillDemo(demoUser1)">
                  <span class="avatar" style="width:32px;height:32px;font-size:0.75rem">AK</span>
                  <div style="text-align:left">
                    <div style="font-weight:700;font-size:0.85rem">Alice ({{ demoUser1 }})</div>
                    <div class="muted" style="font-size:0.74rem">$100k USD · €100k EUR</div>
                  </div>
                </button>
                <button type="button" class="persona" (click)="fillDemo(demoUser2)">
                  <span class="avatar" style="width:32px;height:32px;font-size:0.75rem;background:linear-gradient(135deg,#10b981,#047857);color:#fff">BC</span>
                  <div style="text-align:left">
                    <div style="font-weight:700;font-size:0.85rem">Bob ({{ demoUser2 }})</div>
                    <div class="muted" style="font-size:0.74rem">$100k USD · €100k EUR</div>
                  </div>
                </button>
              </div>
            </div>
          </form>

          <form *ngIf="mode() === 'register'" (ngSubmit)="submitRegister()" method="post">
            <div class="grid-2" style="gap:0.75rem">
              <div class="field">
                <label for="reg-user">Username</label>
                <input id="reg-user" name="username" [(ngModel)]="regForm.username"
                       autocomplete="username" autocorrect="off" autocapitalize="none" spellcheck="false" required>
              </div>
              <div class="field">
                <label for="reg-email">Email</label>
                <input id="reg-email" name="email" type="email" [(ngModel)]="regForm.email" autocomplete="email" required>
              </div>
              <div class="field">
                <label for="reg-fn">First Name</label>
                <input id="reg-fn" name="firstName" [(ngModel)]="regForm.firstName" autocomplete="given-name" required>
              </div>
              <div class="field">
                <label for="reg-ln">Last Name</label>
                <input id="reg-ln" name="lastName" [(ngModel)]="regForm.lastName" autocomplete="family-name" required>
              </div>
              <div class="field">
                <label for="reg-phone">Phone</label>
                <input id="reg-phone" name="phone" type="tel" [(ngModel)]="regForm.phone" autocomplete="tel" required>
              </div>
              <div class="field">
                <label for="reg-dob">Date of Birth</label>
                <input id="reg-dob" name="dateOfBirth" type="date" [(ngModel)]="regForm.dateOfBirth" autocomplete="bday" required>
              </div>
            </div>
            <div class="field">
              <label for="reg-addr">Street Address</label>
              <textarea id="reg-addr" name="address" rows="2" [(ngModel)]="regForm.address" autocomplete="street-address" required></textarea>
            </div>
            <div class="field">
              <label for="reg-pw">Password (min 6 characters)</label>
              <input id="reg-pw" name="password" type="password" [(ngModel)]="regForm.password"
                     autocomplete="new-password" minlength="6" required>
            </div>
            <button type="submit" class="btn-gold" [disabled]="busy()" style="width:100%">
              {{ busy() ? 'Creating Vault...' : 'Create ChessBank Account' }}
            </button>
          </form>
        </div>
      </section>
    </div>
  `,
  styles: [`
    .auth-shell { display: grid; grid-template-columns: 1.05fr 1fr; min-height: 100vh; }
    .showcase {
      background:
        radial-gradient(circle at 15% 20%, rgba(245, 158, 11, 0.16), transparent 45%),
        radial-gradient(circle at 85% 80%, rgba(16, 185, 129, 0.14), transparent 50%),
        var(--bg-elevated);
      border-right: 1px solid var(--border);
      padding: 2.25rem 3rem;
      display: flex; flex-direction: column; justify-content: space-between;
    }
    .brand { display: flex; align-items: center; gap: 0.65rem; }
    .crest {
      width: 38px; height: 38px; border-radius: 10px;
      background: linear-gradient(135deg, #f59e0b, #b45309); color: #090d16;
      display: grid; place-items: center; font-size: 1.35rem; font-weight: 800;
    }
    .hero-copy { margin: 2rem 0; }
    .feature-grid { display: grid; gap: 0.85rem; margin-top: 2rem; }
    .feat {
      padding: 0.9rem 1.05rem; border-radius: 12px;
      background: var(--surface); border: 1px solid var(--border);
      display: flex; flex-direction: column; gap: 0.2rem;
    }
    .feat span { color: var(--muted); font-size: 0.86rem; }
    .auth-panel { display: grid; place-items: center; padding: 2rem; }
    .auth-card { width: 100%; max-width: 520px; padding: 1.75rem; }
    .demo-personas { margin-top: 1.35rem; padding-top: 1.15rem; border-top: 1px dashed var(--border-strong); }
    .persona {
      justify-content: flex-start; padding: 0.55rem 0.75rem; background: var(--bg-elevated);
      border-radius: 12px; min-height: 52px;
    }
    @media (max-width: 960px) {
      .auth-shell { grid-template-columns: 1fr; }
      .showcase { display: none; }
    }
  `]
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly theme = inject(ThemeService);

  readonly envPrefix = this.detectEnvPrefix();
  readonly demoUser1 = `${this.envPrefix}user1`;
  readonly demoUser2 = `${this.envPrefix}user2`;

  readonly mode = signal<'login' | 'register'>('login');
  readonly showPw = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  loginForm = { usernameOrEmail: '', password: '' };
  regForm = {
    username: '', email: '', password: '',
    firstName: '', lastName: '', phone: '',
    dateOfBirth: '1995-01-01', address: ''
  };

  fillDemo(username: string) {
    this.loginForm = { usernameOrEmail: username, password: 'password' };
  }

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

  submitLogin() {
    this.error.set(null);
    this.busy.set(true);
    this.auth.login(this.loginForm.usernameOrEmail, this.loginForm.password).subscribe({
      next: () => { this.busy.set(false); this.router.navigateByUrl('/dashboard'); },
      error: err => { this.busy.set(false); this.error.set(err.error?.error ?? 'Login failed'); }
    });
  }

  submitRegister() {
    this.error.set(null);
    this.busy.set(true);
    this.auth.register(this.regForm).subscribe({
      next: () => { this.busy.set(false); this.router.navigateByUrl('/dashboard'); },
      error: err => { this.busy.set(false); this.error.set(err.error?.error ?? 'Registration failed'); }
    });
  }
}
