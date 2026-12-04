import { Component, effect, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { AuthService } from './core/auth.service';
import { SignalrService } from './core/signalr.service';
import { ThemeService } from './core/theme.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <div class="app-layout" [class.unauth]="!auth.isLoggedIn()">
      <!-- Mobile header -->
      <header class="mobile-bar" *ngIf="auth.isLoggedIn()">
        <button type="button" class="sm" (click)="mobileMenu.set(!mobileMenu())" aria-label="Toggle navigation">☰ Menu</button>
        <div class="brand-inline">
          <span class="crest">♞</span>
          <strong>ChessBank</strong>
        </div>
        <button type="button" class="sm" (click)="theme.toggle()">{{ theme.theme() === 'dark' ? '☀' : '☾' }}</button>
      </header>

      <!-- Persistent Luxury Sidebar -->
      <aside class="sidebar" *ngIf="auth.isLoggedIn()" [class.open]="mobileMenu()">
        <div class="sidebar-top">
          <div class="brand">
            <div class="crest">♞</div>
            <div>
              <div class="brand-title">ChessBank</div>
              <div class="brand-sub">Private Vaults &amp; Arena</div>
            </div>
          </div>
          <button type="button" class="sm close-mobile" (click)="mobileMenu.set(false)" aria-label="Close navigation">✕</button>
        </div>

        <!-- Mini Live Balances -->
        <div class="mini-vaults">
          <div class="mv-status">
            <span class="mv-title">Wallets</span>
            <span class="mv-live" [class.online]="signalr.balanceHubConnected()">
              {{ signalr.balanceHubConnected() ? '● Live' : '○ Syncing' }}
            </span>
          </div>
          <div class="mini-vault" [class.balance-flash]="usdFlash()">
            <span class="mv-cur">USD</span>
            <strong class="mono">{{ usdBalance() | number:'1.2-2' }}</strong>
          </div>
          <div class="mini-vault" [class.balance-flash]="eurFlash()">
            <span class="mv-cur">EUR</span>
            <strong class="mono">{{ eurBalance() | number:'1.2-2' }}</strong>
          </div>
        </div>

        <nav aria-label="Main navigation" class="side-nav" (click)="mobileMenu.set(false)">
          <a routerLink="/dashboard" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/></svg>
            <span>Dashboard</span>
          </a>
          <a routerLink="/balance" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><path d="M21 12V7H5a2 2 0 0 1 0-4h14v4"/><path d="M3 5v14a2 2 0 0 0 2 2h16v-5"/><path d="M18 12a2 2 0 0 0 0 4h4v-4Z"/></svg>
            <span>Wallets &amp; Transfers</span>
          </a>
          <a routerLink="/cards" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><rect x="2" y="5" width="20" height="14" rx="2"/><path d="M2 10h20"/><path d="M6 15h4"/></svg>
            <span>Cards</span>
          </a>
          <a routerLink="/chess" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><path d="M9 21h6m-4-4v4m-4-4h10l-1.5-5.5C14.8 9 16 6.5 14 4c-1-1-3-1.5-4.5-.5L7 6l2.5 1.5L8 11.5z"/></svg>
            <span>Chess Arena</span>
          </a>
          <a routerLink="/friends" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75"/></svg>
            <span>Friends</span>
          </a>
          <a routerLink="/chat" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><path d="M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z"/></svg>
            <span>Messages</span>
          </a>
          <a routerLink="/verification" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="m9 12 2 2 4-4"/></svg>
            <span>Verify ID</span>
          </a>
          <a routerLink="/profile" routerLinkActive="active">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/></svg>
            <span>Profile &amp; Alerts</span>
            <span class="pill-count" *ngIf="unreadCount() > 0">{{ unreadCount() }}</span>
          </a>
        </nav>

        <div class="sidebar-footer">
          <div class="user-card">
            <div class="avatar">{{ initials() }}</div>
            <div style="min-width:0;flex:1">
              <div style="font-weight:700;font-size:0.88rem;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">
                {{ auth.user()?.firstName }} {{ auth.user()?.lastName }}
              </div>
              <div class="muted" style="font-size:0.76rem">
                &#64;{{ auth.user()?.username }} ·
                <span [style.color]="auth.user()?.isVerified ? 'var(--emerald)' : 'var(--gold)'">
                  {{ auth.user()?.isVerified ? 'Verified' : 'Unverified' }}
                </span>
              </div>
            </div>
          </div>
          <div class="row" style="margin-top:0.65rem">
            <button type="button" class="sm" style="flex:1" (click)="theme.toggle()">
              {{ theme.theme() === 'dark' ? '☀ Light' : '☾ Dark' }}
            </button>
            <button type="button" class="sm danger" style="flex:1" (click)="logout()">Logout</button>
          </div>
        </div>
      </aside>

      <main class="main-content">
        <div class="toast-float" role="status" aria-live="polite" *ngIf="toast()">
          <span>✦</span> {{ toast() }}
        </div>
        <div class="page-wrap">
          <router-outlet />
        </div>
      </main>
    </div>
  `,
  styles: [`
    .app-layout { display: grid; grid-template-columns: 268px 1fr; min-height: 100vh; }
    .app-layout.unauth { grid-template-columns: 1fr; }
    .mobile-bar { display: none; }
    .close-mobile { display: none; }

    .sidebar {
      background: var(--bg-elevated);
      border-right: 1px solid var(--border);
      padding: 1.25rem 1rem;
      display: flex;
      flex-direction: column;
      gap: 1.15rem;
      position: sticky;
      top: 0;
      height: 100vh;
      overflow-y: auto;
    }

    .sidebar-top { display: flex; justify-content: space-between; align-items: center; }
    .brand { display: flex; align-items: center; gap: 0.75rem; }
    .crest {
      width: 40px; height: 40px; border-radius: 11px;
      background: linear-gradient(135deg, #f59e0b 0%, #b45309 100%);
      color: #090d16; font-size: 1.45rem; font-weight: 800;
      display: grid; place-items: center; box-shadow: var(--shadow-glow-gold);
    }
    .brand-title { font-weight: 800; font-size: 1.1rem; letter-spacing: -0.02em; }
    .brand-sub { font-size: 0.72rem; color: var(--muted); text-transform: uppercase; letter-spacing: 0.08em; }

    .mini-vaults {
      display: grid; grid-template-columns: 1fr 1fr; gap: 0.4rem 0.5rem;
      background: var(--surface); border: 1px solid var(--border); border-radius: 12px; padding: 0.6rem;
    }
    .mv-status {
      grid-column: 1 / -1; display: flex; justify-content: space-between; align-items: center;
      font-size: 0.66rem; letter-spacing: 0.06em; text-transform: uppercase;
      border-bottom: 1px solid var(--border); padding-bottom: 0.3rem; margin-bottom: 0.1rem;
    }
    .mv-title { color: var(--muted); font-weight: 700; }
    .mv-live { color: var(--muted); font-weight: 700; }
    .mv-live.online { color: var(--emerald); }
    .mini-vault { display: flex; flex-direction: column; border-radius: 8px; padding: 0.15rem 0.25rem; transition: background-color 0.3s ease; }
    .mini-vault.balance-flash { background: rgba(16, 185, 129, 0.18); }
    .mv-cur { font-size: 0.68rem; color: var(--muted); font-weight: 700; letter-spacing: 0.08em; }
    .mini-vault strong { font-size: 0.85rem; color: var(--text); }
    @media (prefers-reduced-motion: reduce) {
      .mini-vault { transition: none; }
    }

    .side-nav { display: flex; flex-direction: column; gap: 0.25rem; flex: 1; }
    .side-nav a {
      display: flex; align-items: center; gap: 0.7rem;
      padding: 0.65rem 0.85rem; border-radius: 10px;
      color: var(--text-soft); font-weight: 600; font-size: 0.9rem;
      text-decoration: none; transition: background-color 0.14s ease, color 0.14s ease;
    }
    .side-nav a:hover { background: var(--surface-2); color: var(--text); text-decoration: none; }
    .side-nav a.active {
      background: var(--gold-soft);
      color: var(--gold);
      border: 1px solid rgba(245, 158, 11, 0.28);
    }
    .pill-count {
      margin-left: auto; background: var(--gold); color: #090d16;
      font-size: 0.72rem; font-weight: 800; padding: 0.1rem 0.48rem; border-radius: 999px;
    }

    .sidebar-footer {
      border-top: 1px solid var(--border);
      padding-top: 0.9rem;
    }
    .user-card { display: flex; align-items: center; gap: 0.65rem; }

    .main-content { min-width: 0; position: relative; }
    .page-wrap { max-width: 1320px; margin: 0 auto; padding: 1.5rem 1.75rem; }
    .unauth .page-wrap { max-width: none; padding: 0; }

    .toast-float {
      position: fixed; bottom: 1.25rem; right: 1.25rem; z-index: 60;
      background: var(--surface); border: 1px solid var(--gold);
      color: var(--text); padding: 0.75rem 1.15rem; border-radius: 12px;
      box-shadow: var(--shadow-md); font-weight: 600; font-size: 0.9rem;
      display: flex; align-items: center; gap: 0.5rem;
    }
    .toast-float span { color: var(--gold); }

    @media (max-width: 960px) {
      .app-layout { grid-template-columns: 1fr; }
      .mobile-bar {
        display: flex; align-items: center; justify-content: space-between;
        padding: 0.65rem 1rem; background: var(--bg-elevated); border-bottom: 1px solid var(--border);
        position: sticky; top: 0; z-index: 30;
      }
      .brand-inline { display: flex; align-items: center; gap: 0.5rem; }
      .brand-inline .crest { width: 30px; height: 30px; font-size: 1rem; }
      .sidebar {
        position: fixed; left: 0; top: 0; bottom: 0; width: 275px; z-index: 50;
        transform: translateX(-105%); transition: transform 0.2s ease; box-shadow: var(--shadow-md);
      }
      .sidebar.open { transform: translateX(0); }
      .close-mobile { display: inline-flex; }
      .page-wrap { padding: 1rem; }
    }
  `]
})
export class AppComponent {
  readonly auth = inject(AuthService);
  readonly theme = inject(ThemeService);
  readonly signalr = inject(SignalrService);
  private readonly http = inject(HttpClient);

  readonly unreadCount = signal(0);
  readonly usdBalance = signal(0);
  readonly eurBalance = signal(0);
  readonly usdFlash = signal(false);
  readonly eurFlash = signal(false);
  readonly toast = signal<string | null>(null);
  readonly mobileMenu = signal(false);

  constructor() {
    effect(() => {
      if (this.auth.isLoggedIn()) {
        this.signalr.startAll();
        this.refreshSidebarData();
      } else {
        this.signalr.stopAll();
      }
    });

    this.signalr.notificationReceived$.subscribe(n => {
      this.unreadCount.update(c => c + 1);
      this.showToast(`${n.title}: ${n.message}`);
      if (n.category === 'Verification') {
        this.auth.refreshMe().subscribe();
      }
    });

    this.signalr.balanceUpdated$.subscribe(evt => {
      if (evt.currency === 'USD') {
        this.usdBalance.set(evt.newBalance);
        this.triggerFlash('USD');
      }
      if (evt.currency === 'EUR') {
        this.eurBalance.set(evt.newBalance);
        this.triggerFlash('EUR');
      }
      this.showToast(`Wallet updated: ${Number(evt.newBalance).toFixed(2)} ${evt.currency}`);
    });

    this.signalr.cardUpdated$.subscribe(evt => {
      const sym = evt.currency === 'USD' ? '$' : '€';
      const last4 = evt.cardLast4 ?? '••••';
      if (evt.action === 'CardToCardReceived') {
        this.showToast(`Card •••• ${last4} received +${sym}${Number(evt.delta).toFixed(2)}`);
      } else if (evt.action === 'CardToCardSent') {
        this.showToast(`Sent from card •••• ${last4}: new balance ${sym}${Number(evt.newCardBalance).toFixed(2)}`);
      } else if (evt.action === 'Created') {
        this.showToast(`New ${evt.network ?? ''} card •••• ${last4} issued`);
      } else if (evt.action === 'Frozen' || evt.action === 'Unfrozen') {
        this.showToast(`Card •••• ${last4} ${evt.action.toLowerCase()}`);
      } else if (evt.action === 'Deleted' && Number(evt.delta) === 0) {
        this.showToast(`Card •••• ${last4} deleted`);
      }
    });

    this.signalr.balanceReconnected$.subscribe(() => this.refreshSidebarData());
  }

  private triggerFlash(currency: 'USD' | 'EUR') {
    const sig = currency === 'USD' ? this.usdFlash : this.eurFlash;
    sig.set(true);
    setTimeout(() => sig.set(false), 900);
  }

  initials(): string {
    const u = this.auth.user();
    if (!u) return 'CB';
    return `${u.firstName?.[0] ?? ''}${u.lastName?.[0] ?? ''}`.toUpperCase() || u.username.slice(0, 2).toUpperCase();
  }

  refreshSidebarData() {
    this.http.get<any[]>('/api/notifications').subscribe({
      next: list => this.unreadCount.set(list.filter(n => !n.isRead).length),
      error: () => {}
    });
    this.http.get<any[]>('/api/balance/me').subscribe({
      next: bals => {
        const usd = bals.find(b => b.currency === 'USD');
        const eur = bals.find(b => b.currency === 'EUR');
        if (usd) this.usdBalance.set(usd.amount);
        if (eur) this.eurBalance.set(eur.amount);
      },
      error: () => {}
    });
  }

  showToast(msg: string) {
    this.toast.set(msg);
    setTimeout(() => { if (this.toast() === msg) this.toast.set(null); }, 4500);
  }

  logout() {
    this.signalr.stopAll();
    this.auth.logout();
  }
}
