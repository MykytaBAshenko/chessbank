import { Component, DestroyRef, ElementRef, OnInit, ViewChild, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';
import { BankCardComponent, BankCardModel } from '../components/bank-card.component';

@Component({
  selector: 'app-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, BankCardComponent],
  template: `
    <div class="between" style="margin-bottom:1.25rem">
      <div>
        <h1 style="margin:0">Good evening, {{ auth.user()?.firstName }}</h1>
      </div>
      <div class="row">
        <button type="button" class="btn-emerald" (click)="openDepositModal()">+ Add Funds</button>
        <a routerLink="/chess"><button type="button" class="btn-gold">♞ Play Staked Chess</button></a>
        <a routerLink="/cards"><button type="button">💳 Manage Cards</button></a>
        <a routerLink="/balance"><button type="button">⇄ Transfer &amp; Codes</button></a>
      </div>
    </div>

    <div class="alert ok" role="status" *ngIf="statusMsg()">{{ statusMsg() }}</div>

    <div class="alert warn" *ngIf="!auth.user()?.isVerified">
      Identity KYC is currently <strong>{{ auth.user()?.verificationStatus }}</strong>. All core features remain unlocked —
      <a routerLink="/verification">verify your passport or ID</a> anytime for a Verified badge.
    </div>

    <!-- Dual Currency Account Cards (Wallet + Card Breakdown) -->
    <div class="grid-2" style="margin-bottom:1.25rem">
      <article class="vault-card" [ngClass]="b.currency.toLowerCase()" *ngFor="let b of balances()">
        <div class="between">
          <span class="vault-label">ChessBank {{ b.currency }} Balance</span>
          <a routerLink="/cards" class="badge" style="background:rgba(255,255,255,0.14);color:#fff;border-color:rgba(255,255,255,0.25);text-decoration:none">
            {{ cardCount(b.currency) }} Card(s) · Manage →
          </a>
        </div>
        <div class="vault-amount">
          {{ b.currency === 'USD' ? '$' : '€' }}{{ b.amount | number:'1.2-2' }}
        </div>
        <div class="vault-meta">
          <span>
            On Cards: <strong class="mono">{{ b.currency === 'USD' ? '$' : '€' }}{{ cardsTotal(b.currency) | number:'1.2-2' }}</strong>
            · Total: <strong class="mono">{{ b.currency === 'USD' ? '$' : '€' }}{{ (b.amount + cardsTotal(b.currency)) | number:'1.2-2' }}</strong>
          </span>
          <span class="mono">Updated {{ b.updatedAtUtc | date:'shortTime' }}</span>
        </div>
      </article>
    </div>

    <!-- Compact Linked Cards Preview Strip -->
    <section class="card" style="margin-bottom:1.25rem" *ngIf="cards().length > 0">
      <div class="between" style="margin-bottom:0.8rem">
        <h2 style="margin:0">Virtual Cards</h2>
        <a routerLink="/cards" style="font-size:0.85rem">Open Cards Hub →</a>
      </div>
      <div class="dash-cards-strip">
        <div *ngFor="let c of cards().slice(0, 3)" class="dash-card-tile">
          <app-bank-card [card]="c" [compact]="true" [interactive]="true" />
          <div class="dash-card-footer">
            <span class="muted" style="font-size:0.75rem">Click number · <strong>CVV ↻</strong> for back</span>
            <a [routerLink]="['/cards']" [queryParams]="{ cardId: c.id }" style="font-size:0.8rem;font-weight:700">
              Transfer →
            </a>
          </div>
        </div>
      </div>
    </section>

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

    <!-- Floating Add Funds Modal -->
    <dialog #depositDialog closedby="any" aria-labelledby="add-funds-title" class="deposit-dialog">
      <div class="between" style="margin-bottom:0.85rem">
        <h1 id="add-funds-title" style="margin:0;font-size:1.3rem">Add Funds to Balance</h1>
        <button type="button" class="sm" (click)="closeDepositModal()" aria-label="Close dialog">✕</button>
      </div>

      <p class="muted" style="margin-top:0;font-size:0.86rem">
        Instantly credit your ChessBank demo wallet — balances update live across the app.
      </p>

      <div class="alert error" role="alert" *ngIf="depositError()">{{ depositError() }}</div>

      <form (ngSubmit)="submitDeposit()" aria-labelledby="add-funds-title">
        <fieldset class="choice-group">
          <legend>Target Wallet</legend>
          <div class="choice-row">
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="depCurrency" value="USD" [(ngModel)]="depositForm.currency">
              <span class="choice-title">USD ($)</span>
              <span class="mono muted" style="font-size:0.8rem">\${{ walletAmount('USD') | number:'1.2-2' }}</span>
            </label>
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="depCurrency" value="EUR" [(ngModel)]="depositForm.currency">
              <span class="choice-title">EUR (€)</span>
              <span class="mono muted" style="font-size:0.8rem">€{{ walletAmount('EUR') | number:'1.2-2' }}</span>
            </label>
          </div>
        </fieldset>

        <div class="row" style="margin-bottom:0.8rem">
          <button type="button" class="chip" (click)="depositForm.amount = 100">+{{ depositForm.currency === 'USD' ? '$' : '€' }}100</button>
          <button type="button" class="chip" (click)="depositForm.amount = 500">+{{ depositForm.currency === 'USD' ? '$' : '€' }}500</button>
          <button type="button" class="chip" (click)="depositForm.amount = 1000">+{{ depositForm.currency === 'USD' ? '$' : '€' }}1,000</button>
          <button type="button" class="chip" (click)="depositForm.amount = 10000">+{{ depositForm.currency === 'USD' ? '$' : '€' }}10,000</button>
        </div>

        <div class="field">
          <label for="dep-amount">Amount ({{ depositForm.currency }})</label>
          <input
            id="dep-amount"
            name="depAmount"
            type="number"
            inputmode="decimal"
            step="0.01"
            min="0.01"
            max="1000000"
            [(ngModel)]="depositForm.amount"
            autofocus
            required>
        </div>

        <div class="field">
          <label for="dep-note">Note (optional)</label>
          <input
            id="dep-note"
            name="depNote"
            [(ngModel)]="depositForm.description"
            maxlength="120"
            placeholder="e.g. Demo deposit for chess & transfers">
        </div>

        <div class="row" style="justify-content:flex-end;margin-top:1rem">
          <button type="button" (click)="closeDepositModal()">Cancel</button>
          <button type="submit" class="btn-emerald" [disabled]="depositing() || !(depositForm.amount > 0)">
            {{ depositing() ? 'Adding Funds...' : ('+ Add ' + depositForm.amount + ' ' + depositForm.currency) }}
          </button>
        </div>
      </form>
    </dialog>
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
    .dash-cards-strip {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(275px, 1fr));
      gap: 0.9rem;
    }
    .dash-card-tile { display: flex; flex-direction: column; gap: 0.45rem; }
    .dash-card-footer {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 0 0.2rem;
    }
    .deposit-dialog { width: min(92vw, 460px); max-width: 460px; }
    dialog:modal { overscroll-behavior: contain; }
    dialog::backdrop {
      overflow: hidden;
      overscroll-behavior: contain;
      background: rgba(0, 0, 0, 0.55);
      backdrop-filter: blur(3px);
    }
    fieldset.choice-group { border: 0; padding: 0; margin: 0 0 0.85rem; }
    fieldset.choice-group legend { font-weight: 600; font-size: 0.84rem; color: var(--text-soft); margin-bottom: 0.45rem; padding: 0; }
    .choice-row { display: grid; grid-template-columns: 1fr 1fr; gap: 0.65rem; }
    .choice-card {
      display: flex; flex-direction: column; gap: 0.15rem;
      padding: 0.65rem 0.85rem; border-radius: 12px;
      background: var(--bg-elevated); border: 2px solid var(--border); cursor: pointer;
    }
    .choice-card:has(> :checked) { border-color: var(--emerald); background: var(--emerald-soft); }
    .choice-card:has(> :focus-visible) { outline: 2px solid var(--gold); outline-offset: 2px; }
    .choice-title { font-weight: 800; font-size: 0.95rem; color: var(--text); }
  `]
})
export class DashboardComponent implements OnInit {
  readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly signalr = inject(SignalrService);
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('depositDialog') depositDialog?: ElementRef<HTMLDialogElement>;

  readonly meId = this.auth.user()?.id ?? '';
  readonly balances = signal<any[]>([]);
  readonly cards = signal<BankCardModel[]>([]);
  readonly transactions = signal<any[]>([]);
  readonly notifications = signal<any[]>([]);
  readonly unreadCount = signal(0);
  readonly openGamesCount = signal(0);
  readonly friendsCount = signal(0);
  readonly statusMsg = signal<string | null>(null);
  readonly depositError = signal<string | null>(null);
  readonly depositing = signal(false);

  depositForm: { currency: 'USD' | 'EUR'; amount: number; description: string } = {
    currency: 'USD',
    amount: 500,
    description: ''
  };

  ngOnInit() {
    this.load();

    this.signalr.balanceUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const list = this.balances();
        const found = list.some(b => b.currency === evt.currency);
        if (found) {
          const nowIso = new Date().toISOString();
          this.balances.set(list.map(b =>
            b.currency === evt.currency ? { ...b, amount: evt.newBalance, updatedAtUtc: nowIso } : b
          ));
        } else {
          this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
        }
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
      });

    this.signalr.cardUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const current = this.cards();
        if (evt.action === 'Deleted') {
          this.cards.set(current.filter(c => c.id !== evt.cardId));
        } else if (current.some(c => c.id === evt.cardId)) {
          const nowIso = new Date().toISOString();
          this.cards.set(current.map(c =>
            c.id === evt.cardId
              ? { ...c, balance: evt.newCardBalance, isFrozen: evt.isFrozen, updatedAtUtc: nowIso }
              : c
          ));
        } else {
          this.http.get<BankCardModel[]>('/api/balance/cards').subscribe(c => this.cards.set(c));
        }
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
      });

    this.signalr.balanceReconnected$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());

    this.signalr.notificationReceived$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.http.get<any[]>('/api/notifications').subscribe(n => {
          this.notifications.set(n);
          this.unreadCount.set(n.filter(x => !x.isRead).length);
        });
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
      });

    this.signalr.chessUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadGamesCount());
  }

  load() {
    this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
    this.http.get<BankCardModel[]>('/api/balance/cards').subscribe(c => this.cards.set(c));
    this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
    this.http.get<any[]>('/api/notifications').subscribe(n => {
      this.notifications.set(n);
      this.unreadCount.set(n.filter(x => !x.isRead).length);
    });
    this.http.get<any[]>('/api/friends').subscribe(f => this.friendsCount.set(f.length));
    this.loadGamesCount();
  }

  cardsTotal(currency: string): number {
    return this.cards()
      .filter(c => c.currency === currency)
      .reduce((acc, c) => acc + Number(c.balance ?? 0), 0);
  }

  cardCount(currency: string): number {
    return this.cards().filter(c => c.currency === currency).length;
  }

  loadGamesCount() {
    this.http.get<any[]>('/api/chess/games').subscribe(g =>
      this.openGamesCount.set(g.filter(x => x.status === 'Waiting' || x.status === 'Active').length)
    );
  }

  isOutgoing(t: any): boolean {
    if (t.type === 'ChessEscrow' || t.type === 'CardTopUp' || t.type === 'BankFee' || t.type === 'CurrencyExchange') return true;
    if ((t.type === 'Transfer' || t.type === 'CardToCard') && t.fromUserId === this.meId && t.toUserId !== this.meId) return true;
    return false;
  }

  txIcon(type: string): string {
    switch (type) {
      case 'ChessWin': return '🏆';
      case 'ChessEscrow': return '♞';
      case 'ChessRefund': return '↩';
      case 'Cheatcode': return '✦';
      case 'Transfer': return '⇄';
      case 'CardTopUp': return '💳';
      case 'CardWithdraw': return '↩';
      case 'CardToCard': return '⇄';
      case 'CurrencyExchange': return '💱';
      case 'Deposit': return '💵';
      case 'BankFee': return '🏦';
      default: return '◈';
    }
  }

  walletAmount(currency: string): number {
    return Number(this.balances().find(b => b.currency === currency)?.amount ?? 0);
  }

  openDepositModal() {
    this.depositError.set(null);
    this.depositForm = { currency: 'USD', amount: 500, description: '' };
    const dlg = this.depositDialog?.nativeElement;
    if (dlg && !dlg.open) {
      this.wireClosedByFallback(dlg);
      dlg.showModal();
    }
  }

  closeDepositModal() {
    this.depositDialog?.nativeElement.close();
  }

  submitDeposit() {
    this.depositError.set(null);
    this.depositing.set(true);
    this.http.post<any>('/api/balance/deposit', {
      currency: this.depositForm.currency,
      amount: Number(this.depositForm.amount),
      description: this.depositForm.description
    }).subscribe({
      next: res => {
        this.depositing.set(false);
        this.closeDepositModal();
        const sym = res.currency === 'USD' ? '$' : '€';
        this.statusMsg.set(`Added funds! New ${res.currency} wallet balance: ${sym}${Number(res.newBalance).toFixed(2)}`);
        setTimeout(() => this.statusMsg.set(null), 5000);
      },
      error: err => {
        this.depositing.set(false);
        this.depositError.set(err.error?.error ?? 'Failed to add funds.');
      }
    });
  }

  private wireClosedByFallback(dlg: HTMLDialogElement) {
    if ('closedBy' in HTMLDialogElement.prototype || (dlg as any).__cbWired) return;
    (dlg as any).__cbWired = true;
    let pressedOutside = false;
    const isOutside = (e: PointerEvent) => {
      const r = dlg.getBoundingClientRect();
      return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
    };
    dlg.addEventListener('pointerdown', e => { pressedOutside = isOutside(e); });
    dlg.addEventListener('pointerup', e => { if (pressedOutside && isOutside(e)) dlg.close(); });
  }
}
