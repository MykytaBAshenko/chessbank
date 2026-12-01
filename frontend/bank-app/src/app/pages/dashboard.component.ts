import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [CommonModule, RouterLink],
  template: `
    <div class="between" style="margin-bottom:1.25rem">
      <div>
        <h1>Good evening, {{ auth.user()?.firstName }}</h1>
        <p class="muted" style="margin:0">Real-time multi-currency vaults, staked chess action, and account activity.</p>
      </div>
      <div class="row">
        <a routerLink="/chess"><button type="button" class="btn-gold">♞ Play Staked Chess</button></a>
        <a routerLink="/balance"><button type="button" class="btn-emerald">⇄ Transfer &amp; Codes</button></a>
      </div>
    </div>

    <div class="alert warn" *ngIf="!auth.user()?.isVerified">
      Identity KYC is currently <strong>{{ auth.user()?.verificationStatus }}</strong>. All core features remain unlocked —
      <a routerLink="/verification">verify your passport or ID</a> anytime for a Verified badge.
    </div>

    <!-- Dual Virtual Bank Cards -->
    <div class="grid-2" style="margin-bottom:1.25rem">
      <div class="vault-card" [ngClass]="b.currency.toLowerCase()" *ngFor="let b of balances()">
        <div class="between">
          <span class="vault-label">ChessBank {{ b.currency }} Vault</span>
          <span class="badge" style="background:rgba(255,255,255,0.14);color:#fff;border-color:rgba(255,255,255,0.25)">
            LIVE · {{ b.currency }}
          </span>
        </div>
        <div class="vault-amount">
          {{ b.currency === 'USD' ? '$' : '€' }}{{ b.amount | number:'1.2-2' }}
        </div>
        <div class="vault-meta">
          <span>Account Holder: {{ auth.user()?.firstName }} {{ auth.user()?.lastName }}</span>
          <span class="mono">Updated {{ b.updatedAtUtc | date:'shortTime' }}</span>
        </div>
      </div>
    </div>

    <!-- 4 KPI Tiles -->
    <div class="grid-4" style="margin-bottom:1.25rem">
      <div class="card">
        <div class="muted" style="font-size:0.8rem;font-weight:700;text-transform:uppercase">Open Chess Tables</div>
        <div class="mono" style="font-size:1.7rem;font-weight:800;margin:0.25rem 0">{{ openGamesCount() }}</div>
        <a routerLink="/chess" style="font-size:0.84rem">Enter Chess Arena →</a>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.8rem;font-weight:700;text-transform:uppercase">Friends Connected</div>
        <div class="mono" style="font-size:1.7rem;font-weight:800;margin:0.25rem 0">{{ friendsCount() }}</div>
        <a routerLink="/friends" style="font-size:0.84rem">Manage friends →</a>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.8rem;font-weight:700;text-transform:uppercase">Unread Alerts</div>
        <div class="mono" style="font-size:1.7rem;font-weight:800;margin:0.25rem 0">{{ unreadCount() }}</div>
        <a routerLink="/profile" style="font-size:0.84rem">Open inbox →</a>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.8rem;font-weight:700;text-transform:uppercase">KYC Status</div>
        <div style="margin:0.45rem 0">
          <span class="badge" [class.ok]="auth.user()?.isVerified" [class.warn]="!auth.user()?.isVerified">
            {{ auth.user()?.verificationStatus }}
          </span>
        </div>
        <a routerLink="/verification" style="font-size:0.84rem">Identity settings →</a>
      </div>
    </div>

    <!-- Clean 2-Column Activity Feed & Alerts (no cramped tables!) -->
    <div class="grid-2">
      <section class="card">
        <div class="between" style="margin-bottom:0.9rem">
          <h2 style="margin:0">Recent Ledger Activity</h2>
          <a routerLink="/balance" style="font-size:0.85rem">Full Ledger →</a>
        </div>
        <div class="feed-list">
          <div class="feed-item" *ngFor="let t of transactions().slice(0, 6)">
            <div class="feed-icon" [class.neg]="isOutgoing(t)" [class.pos]="!isOutgoing(t)">
              {{ txIcon(t.type) }}
            </div>
            <div style="flex:1;min-width:0">
              <div style="font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">
                {{ t.description || t.type }}
              </div>
              <div class="muted" style="font-size:0.78rem">
                {{ t.type }} · {{ t.createdAtUtc | date:'MMM d, HH:mm' }}
              </div>
            </div>
            <div style="text-align:right">
              <div class="mono" style="font-weight:700"
                   [style.color]="t.status === 'Rejected' ? 'var(--muted)' : (isOutgoing(t) ? 'var(--danger)' : 'var(--emerald)')">
                {{ isOutgoing(t) ? '-' : '+' }}{{ t.amount | number:'1.2-2' }} {{ t.currency }}
              </div>
              <span class="badge" [class.ok]="t.status === 'Completed'" [class.bad]="t.status === 'Rejected'">{{ t.status }}</span>
            </div>
          </div>
          <p class="muted" *ngIf="transactions().length === 0">No transactions yet. Try redeeming a cheatcode!</p>
        </div>
      </section>

      <section class="card">
        <div class="between" style="margin-bottom:0.9rem">
          <h2 style="margin:0">Live Notifications</h2>
          <a routerLink="/profile" style="font-size:0.85rem">View All →</a>
        </div>
        <div class="feed-list">
          <div class="feed-item" *ngFor="let n of notifications().slice(0, 6)">
            <div class="feed-icon">{{ n.category === 'Chess' ? '♞' : n.category === 'Balance' ? '💳' : '🔔' }}</div>
            <div style="flex:1;min-width:0">
              <div class="between">
                <strong style="font-size:0.92rem">{{ n.title }}</strong>
                <span class="badge" [class.warn]="!n.isRead" [class.ok]="n.isRead">{{ n.isRead ? 'Read' : 'New' }}</span>
              </div>
              <div class="muted" style="font-size:0.84rem;margin-top:0.15rem">{{ n.message }}</div>
            </div>
          </div>
          <p class="muted" *ngIf="notifications().length === 0">No notifications yet.</p>
        </div>
      </section>
    </div>
  `,
  styles: [`
    .feed-list { display: flex; flex-direction: column; gap: 0.65rem; }
    .feed-item {
      display: flex; align-items: center; gap: 0.8rem;
      padding: 0.7rem 0.85rem; border-radius: 12px;
      background: var(--bg-elevated); border: 1px solid var(--border);
    }
    .feed-icon {
      width: 38px; height: 38px; border-radius: 10px; flex-shrink: 0;
      display: grid; place-items: center; font-size: 1.05rem;
      background: var(--surface-2); border: 1px solid var(--border);
    }
    .feed-icon.pos { background: var(--emerald-soft); color: var(--emerald); }
    .feed-icon.neg { background: var(--danger-soft); color: var(--danger); }
  `]
})
export class DashboardComponent implements OnInit {
  readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly signalr = inject(SignalrService);

  readonly meId = this.auth.user()?.id ?? '';
  readonly balances = signal<any[]>([]);
  readonly transactions = signal<any[]>([]);
  readonly notifications = signal<any[]>([]);
  readonly unreadCount = signal(0);
  readonly openGamesCount = signal(0);
  readonly friendsCount = signal(0);

  ngOnInit() {
    this.load();
    this.signalr.balanceUpdated$.subscribe(() => this.load());
    this.signalr.notificationReceived$.subscribe(() => this.load());
    this.signalr.chessUpdated$.subscribe(() => this.loadGamesCount());
  }

  load() {
    this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
    this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
    this.http.get<any[]>('/api/notifications').subscribe(n => {
      this.notifications.set(n);
      this.unreadCount.set(n.filter(x => !x.isRead).length);
    });
    this.http.get<any[]>('/api/friends').subscribe(f => this.friendsCount.set(f.length));
    this.loadGamesCount();
  }

  loadGamesCount() {
    this.http.get<any[]>('/api/chess/games').subscribe(g =>
      this.openGamesCount.set(g.filter(x => x.status === 'Waiting' || x.status === 'Active').length)
    );
  }

  isOutgoing(t: any): boolean {
    if (t.type === 'ChessEscrow') return true;
    if (t.type === 'Transfer' && t.fromUserId === this.meId && t.toUserId !== this.meId) return true;
    return false;
  }

  txIcon(type: string): string {
    switch (type) {
      case 'ChessWin': return '🏆';
      case 'ChessEscrow': return '♞';
      case 'ChessRefund': return '↩';
      case 'Cheatcode': return '✦';
      case 'Transfer': return '⇄';
      default: return '◈';
    }
  }
}
