import { Component, effect, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AdminAuthService } from './core/admin-auth.service';
import { AdminThemeService } from './core/theme.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="admin-layout" [class.unauth]="!auth.isAdmin()">
      <header class="mobile-bar" *ngIf="auth.isAdmin()">
        <button type="button" class="sm" (click)="menuOpen.set(!menuOpen())">☰ Menu</button>
        <strong>🛡 ChessBank Admin</strong>
        <button type="button" class="sm" (click)="theme.toggle()">{{ theme.theme() === 'dark' ? '☀' : '☾' }}</button>
      </header>

      <aside class="sidebar" *ngIf="auth.isAdmin()" [class.open]="menuOpen()">
        <div class="between">
          <div class="row">
            <div class="crest">🛡</div>
            <div>
              <div style="font-weight:800;font-size:1.05rem">ChessBank</div>
              <div class="muted" style="font-size:0.7rem;text-transform:uppercase;letter-spacing:0.08em">Admin Control Plane</div>
            </div>
          </div>
          <button type="button" class="sm close-mobile" (click)="menuOpen.set(false)">✕</button>
        </div>

        <nav aria-label="Admin navigation" class="side-nav" (click)="menuOpen.set(false)">
          <a routerLink="/dashboard" routerLinkActive="active">📊 Overview &amp; KPIs</a>
          <a routerLink="/users" routerLinkActive="active">👥 User Directory</a>
          <a routerLink="/balances" routerLinkActive="active">💳 Balances &amp; Cheatcodes</a>
          <a routerLink="/verifications" routerLinkActive="active">🪪 KYC Verifications</a>
          <a routerLink="/chats" routerLinkActive="active">💬 Support &amp; Chats</a>
          <a routerLink="/chess" routerLinkActive="active">♞ Chess Monitor</a>
          <a routerLink="/audit" routerLinkActive="active">📜 Alerts &amp; Audit Logs</a>
        </nav>

        <div class="ext-links">
          <div class="between" style="margin-bottom:0.4rem">
            <span class="muted" style="font-size:0.7rem;font-weight:700;text-transform:uppercase">Local Tools</span>
            <span class="badge" [class.ok]="auth.balanceHubConnected()" [class.warn]="!auth.balanceHubConnected()" style="font-size:0.65rem">
              {{ auth.balanceHubConnected() ? '● Live Sockets' : '○ Connecting...' }}
            </span>
          </div>
          <a href="http://localhost:4200" target="_blank" rel="noopener">↗ Bank App (:4200)</a>
          <a href="http://localhost:8025" target="_blank" rel="noopener">↗ Mailpit Inbox (:8025)</a>
          <a href="http://localhost:8085" target="_blank" rel="noopener">↗ Kafka UI (:8085)</a>
        </div>

        <div class="sidebar-footer">
          <div class="muted" style="font-size:0.8rem;margin-bottom:0.5rem">
            Signed in as <strong>{{ auth.user()?.username }}</strong>
          </div>
          <div class="row">
            <button type="button" class="sm" style="flex:1" (click)="theme.toggle()">
              {{ theme.theme() === 'dark' ? '☀ Light' : '☾ Dark' }}
            </button>
            <button type="button" class="sm danger" style="flex:1" (click)="auth.logout()">Logout</button>
          </div>
        </div>
      </aside>

      <main class="main-content">
        <div class="page-wrap">
          <router-outlet />
        </div>
      </main>
    </div>
  `,
  styles: [`
    .admin-layout { display: grid; grid-template-columns: 262px 1fr; min-height: 100vh; }
    .admin-layout.unauth { grid-template-columns: 1fr; }
    .mobile-bar { display: none; }
    .close-mobile { display: none; }
    .sidebar {
      background: var(--bg-elevated); border-right: 1px solid var(--border);
      padding: 1.25rem 1rem; display: flex; flex-direction: column; gap: 1.15rem;
      position: sticky; top: 0; height: 100vh; overflow-y: auto;
    }
    .crest {
      width: 38px; height: 38px; border-radius: 10px;
      background: linear-gradient(135deg, #8b5cf6, #6d28d9); color: #fff;
      display: grid; place-items: center; font-size: 1.25rem;
    }
    .side-nav { display: flex; flex-direction: column; gap: 0.25rem; flex: 1; }
    .side-nav a {
      text-decoration: none; color: var(--text-soft); padding: 0.62rem 0.85rem;
      border-radius: 10px; font-weight: 600; font-size: 0.89rem;
    }
    .side-nav a:hover { background: var(--surface-2); color: var(--text); }
    .side-nav a.active { background: var(--accent-soft); color: var(--accent); border: 1px solid rgba(167, 139, 250, 0.3); }
    .ext-links { display: flex; flex-direction: column; gap: 0.25rem; padding: 0.75rem; border-radius: 12px; background: var(--surface); border: 1px solid var(--border); }
    .ext-links a { font-size: 0.8rem; color: var(--muted); text-decoration: none; }
    .ext-links a:hover { color: var(--accent); }
    .sidebar-footer { border-top: 1px solid var(--border); padding-top: 0.85rem; }
    .page-wrap { max-width: 1340px; margin: 0 auto; padding: 1.5rem 1.75rem; }
    .unauth .page-wrap { max-width: none; padding: 0; }
    @media (max-width: 960px) {
      .admin-layout { grid-template-columns: 1fr; }
      .mobile-bar { display: flex; justify-content: space-between; align-items: center; padding: 0.65rem 1rem; background: var(--bg-elevated); border-bottom: 1px solid var(--border); position: sticky; top: 0; z-index: 30; }
      .sidebar { position: fixed; left: 0; top: 0; bottom: 0; width: 268px; z-index: 50; transform: translateX(-105%); transition: transform 0.2s ease; }
      .sidebar.open { transform: translateX(0); }
      .close-mobile { display: inline-flex; }
      .page-wrap { padding: 1rem; }
    }
  `]
})
export class AppComponent {
  readonly auth = inject(AdminAuthService);
  readonly theme = inject(AdminThemeService);
  readonly menuOpen = signal(false);

  constructor() {
    effect(() => { if (this.auth.isAdmin()) this.auth.startHub(); });
  }
}
