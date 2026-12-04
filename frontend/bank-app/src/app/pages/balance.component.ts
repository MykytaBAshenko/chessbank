import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';
import { BankCardComponent, BankCardModel } from '../components/bank-card.component';

@Component({
  selector: 'app-balance',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, BankCardComponent],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Wallets, Cards &amp; Transfers</h1>
        <p class="muted" style="margin:0">Multi-currency accounts, linked virtual cards, peer transfers, and cheatcodes.</p>
      </div>
      <div class="tabs" role="tablist">
        <button type="button" [class.active]="actionTab() === 'transfer'" (click)="actionTab.set('transfer')">Send Money</button>
        <button type="button" [class.active]="actionTab() === 'exchange'" (click)="actionTab.set('exchange')">Exchange (FX)</button>
        <button type="button" [class.active]="actionTab() === 'cheatcode'" (click)="actionTab.set('cheatcode')">Cheatcodes</button>
        <button type="button" [class.active]="actionTab() === 'request'" (click)="actionTab.set('request')">
          Requests <span *ngIf="pendingIncomingCount() > 0">({{ pendingIncomingCount() }})</span>
        </button>
      </div>
    </div>

    <div class="alert ok" role="status" *ngIf="statusMsg()">{{ statusMsg() }}</div>
    <div class="alert error" role="alert" *ngIf="errorMsg()">{{ errorMsg() }}</div>

    <!-- Live FX Rate Banner -->
    <div class="card-subtle between" style="margin-bottom:1.15rem" *ngIf="fxRate() as fx">
      <div class="row">
        <span class="badge" [class.ok]="fx.mode === 'Live'" [class.warn]="fx.mode === 'Manual'">
          {{ fx.mode === 'Live' ? '● Live FX' : '✎ Admin Override' }}
        </span>
        <strong class="mono">1 EUR = {{ fx.effectiveEurToUsd | number:'1.4-4' }} USD</strong>
        <span class="muted">·</span>
        <strong class="mono">1 USD = {{ fx.effectiveUsdToEur | number:'1.4-4' }} EUR</strong>
      </div>
      <div class="muted" style="font-size:0.8rem">
        Source: {{ fx.liveSource }} · Cross-currency bank fee: <strong>0.50 + 1%</strong>
      </div>
    </div>

    <!-- Rewritten Account Overview Cards (Wallet + Linked Card Breakdown) -->
    <div class="grid-2" style="margin-bottom:1.25rem">
      <article class="vault-card" [ngClass]="b.currency.toLowerCase()" *ngFor="let b of balances()">
        <div class="between">
          <span class="vault-label">{{ b.currency }} Account</span>
          <a routerLink="/cards" class="vault-link">Manage Cards →</a>
        </div>
        <div class="vault-amount">{{ b.currency === 'USD' ? '$' : '€' }}{{ b.amount | number:'1.2-2' }}</div>
        <div class="vault-breakdown">
          <div>
            <span class="vb-cap">On {{ cardCount(b.currency) }} Card(s)</span>
            <strong class="mono">{{ b.currency === 'USD' ? '$' : '€' }}{{ cardsTotal(b.currency) | number:'1.2-2' }}</strong>
          </div>
          <div>
            <span class="vb-cap">Combined Total</span>
            <strong class="mono">{{ b.currency === 'USD' ? '$' : '€' }}{{ (b.amount + cardsTotal(b.currency)) | number:'1.2-2' }}</strong>
          </div>
          <div>
            <span class="vb-cap">Updated</span>
            <strong class="mono">{{ b.updatedAtUtc | date:'shortTime' }}</strong>
          </div>
        </div>
      </article>
    </div>

    <!-- Linked Virtual Cards Strip -->
    <section class="card" style="margin-bottom:1.25rem">
      <div class="between" style="margin-bottom:0.9rem">
        <div>
          <h2 style="margin:0">Your Virtual Cards</h2>
          <p class="muted" style="margin:0;font-size:0.84rem">
            Real 16-digit Visa &amp; Mastercard cards — click any card to top up, withdraw, freeze, or delete.
          </p>
        </div>
        <div class="row">
          <button type="button" class="sm" [attr.aria-pressed]="revealCards()" (click)="revealCards.set(!revealCards())">
            {{ revealCards() ? '🙈 Hide Details' : '👁 Show Details' }}
          </button>
          <a routerLink="/cards"><button type="button" class="sm btn-gold">+ Manage &amp; Create Cards</button></a>
        </div>
      </div>

      <div class="cards-strip" *ngIf="cards().length > 0; else noCardsState">
        <div *ngFor="let c of cards()" class="card-tile">
          <app-bank-card [card]="c" [revealed]="revealCards()" [compact]="true" [interactive]="true" />
          <div class="card-tile-footer">
            <span class="muted" style="font-size:0.76rem">
              Click number to show · <strong>CVV ↻</strong> for back
            </span>
            <a [routerLink]="['/cards']" [queryParams]="{ cardId: c.id }" style="font-size:0.82rem;font-weight:700">
              Manage &amp; Transfer →
            </a>
          </div>
        </div>
      </div>
      <ng-template #noCardsState>
        <div class="between card-subtle">
          <span class="muted">No virtual cards created yet.</span>
          <a routerLink="/cards"><button type="button" class="sm btn-gold">Create First Card →</button></a>
        </div>
      </ng-template>
    </section>

    <!-- Action Panel -->
    <section class="card" style="margin-bottom:1.25rem">
      <form *ngIf="actionTab() === 'transfer'" (ngSubmit)="sendTransfer()">
        <h2>Send Peer Transfer</h2>
        <div class="grid-4">
          <div class="field">
            <label for="tr-user">Recipient</label>
            <select id="tr-user" name="toUserId" [(ngModel)]="transfer.toUserId" required>
              <option value="">-- Select User --</option>
              <option *ngFor="let u of users()" [value]="u.id">&#64;{{ u.username }} ({{ u.firstName }} {{ u.lastName }})</option>
            </select>
          </div>
          <div class="field">
            <label for="tr-cur">Your Wallet Currency</label>
            <select id="tr-cur" name="currency" [(ngModel)]="transfer.currency" (ngModelChange)="onTransferSourceCurrencyChange($event)">
              <option value="USD">USD ($)</option>
              <option value="EUR">EUR (€)</option>
            </select>
          </div>
          <div class="field">
            <label for="tr-tcur">Recipient Receives In</label>
            <select id="tr-tcur" name="targetCurrency" [(ngModel)]="transfer.targetCurrency">
              <option value="USD">USD ($)</option>
              <option value="EUR">EUR (€)</option>
            </select>
          </div>
          <div class="field">
            <label for="tr-amt">Amount ({{ transfer.currency }})</label>
            <input id="tr-amt" name="amount" type="number" step="0.01" min="0.01" [(ngModel)]="transfer.amount" required>
          </div>
        </div>
        <div class="field">
          <label for="tr-desc">Note</label>
          <input id="tr-desc" name="description" [(ngModel)]="transfer.description" placeholder="Optional reference">
        </div>
        <div class="card-subtle between" style="margin-bottom:0.9rem" *ngIf="transfer.currency !== transfer.targetCurrency && transfer.amount > 0">
          <div>
            <span class="muted" style="font-size:0.84rem">Cross-currency conversion ({{ transfer.currency }} → {{ transfer.targetCurrency }}): </span>
            <strong class="mono">Recipient gets {{ previewConverted(transfer.currency, transfer.targetCurrency, transfer.amount) | number:'1.2-2' }} {{ transfer.targetCurrency }}</strong>
          </div>
          <div class="mono" style="font-size:0.84rem">
            Fee: <strong>{{ previewFee(transfer.amount) | number:'1.2-2' }} {{ transfer.currency }}</strong> ·
            Total Debit: <strong>{{ (transfer.amount + previewFee(transfer.amount)) | number:'1.2-2' }} {{ transfer.currency }}</strong>
          </div>
        </div>
        <button type="submit" class="btn-gold">
          {{ transfer.currency === transfer.targetCurrency
            ? 'Transfer Money'
            : 'Send ' + transfer.amount + ' ' + transfer.currency + ' → ' + transfer.targetCurrency }}
        </button>
      </form>

      <form *ngIf="actionTab() === 'exchange'" (ngSubmit)="exchangeOwnBalance()">
        <div class="between" style="margin-bottom:0.75rem">
          <div>
            <h2 style="margin:0">Convert Your Balance (USD ↔ EUR)</h2>
            <p class="muted" style="margin:0.2rem 0 0;font-size:0.86rem">
              Instant exchange between your own USD and EUR wallets. Bank commission: 0.50 + 1%.
            </p>
          </div>
          <button type="button" class="sm" (click)="swapExchangeCurrencies()">⇄ Swap Currencies</button>
        </div>

        <div class="grid-4">
          <div class="field">
            <label for="ex-from">From Balance</label>
            <select id="ex-from" name="fromCurrency" [(ngModel)]="exchange.fromCurrency" (ngModelChange)="onExchangeFromChange($event)">
              <option value="USD">USD ($)</option>
              <option value="EUR">EUR (€)</option>
            </select>
          </div>
          <div class="field">
            <label for="ex-to">To Balance</label>
            <select id="ex-to" name="toCurrency" [(ngModel)]="exchange.toCurrency">
              <option value="EUR">EUR (€)</option>
              <option value="USD">USD ($)</option>
            </select>
          </div>
          <div class="field">
            <label for="ex-amt">Amount ({{ exchange.fromCurrency }})</label>
            <input id="ex-amt" name="exAmount" type="number" step="0.01" min="0.01" [(ngModel)]="exchange.amount" required>
          </div>
          <div class="field">
            <label for="ex-desc">Reference</label>
            <input id="ex-desc" name="exDesc" [(ngModel)]="exchange.description" placeholder="Optional note">
          </div>
        </div>

        <div class="row" style="margin-bottom:0.9rem">
          <button type="button" class="chip" (click)="exchange.amount = 50">50 {{ exchange.fromCurrency }}</button>
          <button type="button" class="chip" (click)="exchange.amount = 100">100 {{ exchange.fromCurrency }}</button>
          <button type="button" class="chip" (click)="exchange.amount = 500">500 {{ exchange.fromCurrency }}</button>
        </div>

        <div class="card-subtle grid-4" style="margin-bottom:1rem" *ngIf="exchange.fromCurrency !== exchange.toCurrency && exchange.amount > 0">
          <div>
            <div class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">Applied Rate</div>
            <strong class="mono">1 {{ exchange.fromCurrency }} = {{ effectiveRate(exchange.fromCurrency, exchange.toCurrency) | number:'1.4-4' }} {{ exchange.toCurrency }}</strong>
          </div>
          <div>
            <div class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">Bank Fee (0.50 + 1%)</div>
            <strong class="mono">{{ previewFee(exchange.amount) | number:'1.2-2' }} {{ exchange.fromCurrency }}</strong>
          </div>
          <div>
            <div class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">Total Debit</div>
            <strong class="mono">{{ (exchange.amount + previewFee(exchange.amount)) | number:'1.2-2' }} {{ exchange.fromCurrency }}</strong>
          </div>
          <div>
            <div class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">You Receive</div>
            <strong class="mono" style="color:var(--emerald)">+{{ previewConverted(exchange.fromCurrency, exchange.toCurrency, exchange.amount) | number:'1.2-2' }} {{ exchange.toCurrency }}</strong>
          </div>
        </div>

        <button type="submit" class="btn-gold" [disabled]="exchange.fromCurrency === exchange.toCurrency || !(exchange.amount > 0)">
          Exchange {{ exchange.amount | number:'1.2-2' }} {{ exchange.fromCurrency }} → {{ exchange.toCurrency }}
        </button>
      </form>

      <div *ngIf="actionTab() === 'cheatcode'">
        <h2>Redeem Development Cheatcode</h2>
        <p class="muted" style="margin-top:0">Click a preset code or enter any active admin-issued code (1 redemption per user):</p>
        <div class="row" style="margin-bottom:1rem">
          <button type="button" class="chip" *ngFor="let code of presetCodes"
                  [class.selected]="cheatcode === code" (click)="cheatcode = code">{{ code }}</button>
        </div>
        <form (ngSubmit)="redeemCode()" class="row">
          <input id="cc-code" name="code" [(ngModel)]="cheatcode" placeholder="Enter code e.g. 10000EURO"
                 autocorrect="off" autocapitalize="characters" spellcheck="false" required style="flex:1;max-width:340px">
          <button type="submit" class="btn-gold">Redeem Cheatcode</button>
        </form>
      </div>

      <div *ngIf="actionTab() === 'request'">
        <h2>Peer Money Requests</h2>
        <form (ngSubmit)="createMoneyRequest()" class="grid-4" style="margin-bottom:1rem">
          <div class="field">
            <label for="mr-user">Request From</label>
            <select id="mr-user" name="payerUserId" [(ngModel)]="moneyReq.payerUserId" required>
              <option value="">-- Select User --</option>
              <option *ngFor="let u of users()" [value]="u.id">&#64;{{ u.username }}</option>
            </select>
          </div>
          <div class="field">
            <label for="mr-cur">Currency</label>
            <select id="mr-cur" name="mrCurrency" [(ngModel)]="moneyReq.currency">
              <option value="USD">USD</option>
              <option value="EUR">EUR</option>
            </select>
          </div>
          <div class="field">
            <label for="mr-amt">Amount</label>
            <input id="mr-amt" name="mrAmount" type="number" step="0.01" min="0.01" [(ngModel)]="moneyReq.amount" required>
          </div>
          <div class="field">
            <label for="mr-note">Note</label>
            <div class="row">
              <input id="mr-note" name="mrNote" [(ngModel)]="moneyReq.note" placeholder="Match buy-in" style="flex:1">
              <button type="submit" class="btn-gold">Send</button>
            </div>
          </div>
        </form>

        <div class="table-wrapper" tabindex="0" role="region" aria-label="Money requests" *ngIf="moneyRequests().length > 0">
          <table>
            <thead><tr><th>Direction</th><th>Amount</th><th>Note</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>
              <tr *ngFor="let m of moneyRequests()">
                <td data-label="Direction">{{ m.payerUserId === meId ? 'Incoming (You pay)' : 'Outgoing (Requested)' }}</td>
                <td data-label="Amount" class="mono"><strong>{{ m.amount | number:'1.2-2' }} {{ m.currency }}</strong></td>
                <td data-label="Note">{{ m.note || '-' }}</td>
                <td data-label="Status">
                  <span class="badge" [class.ok]="m.status === 'Accepted'" [class.warn]="m.status === 'Pending'" [class.bad]="m.status === 'Declined'">
                    {{ m.status }}
                  </span>
                </td>
                <td data-label="Action">
                  <div class="row" *ngIf="m.status === 'Pending' && m.payerUserId === meId">
                    <button type="button" class="sm btn-emerald" (click)="acceptReq(m.id)">Pay Now</button>
                    <button type="button" class="sm danger" (click)="declineReq(m.id)">Decline</button>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </section>

    <!-- Full-Width Transaction Ledger -->
    <section class="card">
      <div class="between" style="margin-bottom:0.9rem">
        <div class="row">
          <h2 style="margin:0">Transaction Ledger</h2>
          <div class="row">
            <button type="button" class="chip" *ngFor="let f of typeFilters"
                    [class.selected]="typeFilter() === f" (click)="typeFilter.set(f)">{{ f }}</button>
          </div>
        </div>
        <div class="row">
          <input [(ngModel)]="searchText" name="txSearch" placeholder="Filter description..." style="min-height:36px;padding:0.35rem 0.7rem">
          <button type="button" class="sm" (click)="load()">Refresh</button>
        </div>
      </div>

      <div class="table-wrapper" tabindex="0" role="region" aria-label="Transaction history">
        <table>
          <thead>
            <tr>
              <th>Date</th>
              <th>Type</th>
              <th>Amount</th>
              <th>Status</th>
              <th>Description</th>
            </tr>
          </thead>
          <tbody>
            <tr *ngFor="let t of filteredTransactions()">
              <td data-label="Date" class="mono muted">{{ t.createdAtUtc | date:'MMM d, HH:mm:ss' }}</td>
              <td data-label="Type"><span class="badge info">{{ t.type }}</span></td>
              <td data-label="Amount" class="mono" style="font-weight:700"
                  [style.color]="t.status === 'Rejected' ? 'var(--muted)' : (isOutgoing(t) ? 'var(--danger)' : 'var(--emerald)')">
                {{ isOutgoing(t) ? '-' : '+' }}{{ t.amount | number:'1.2-2' }} {{ t.currency }}
              </td>
              <td data-label="Status">
                <span class="badge" [class.ok]="t.status === 'Completed'" [class.bad]="t.status === 'Rejected'">{{ t.status }}</span>
              </td>
              <td data-label="Description">{{ t.description }}</td>
            </tr>
            <tr *ngIf="filteredTransactions().length === 0">
              <td colspan="5" class="muted">No matching transactions.</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: [`
    .vault-link {
      font-size: 0.78rem;
      font-weight: 700;
      color: #ffffff;
      background: rgba(255, 255, 255, 0.14);
      border: 1px solid rgba(255, 255, 255, 0.25);
      padding: 0.2rem 0.65rem;
      border-radius: 999px;
      text-decoration: none;
    }
    .vault-link:hover { background: rgba(255, 255, 255, 0.24); text-decoration: none; }
    .vault-breakdown {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 0.5rem;
      border-top: 1px solid rgba(255, 255, 255, 0.16);
      padding-top: 0.65rem;
      margin-top: 0.35rem;
    }
    .vault-breakdown > div { display: flex; flex-direction: column; }
    .vb-cap {
      font-size: 0.68rem;
      text-transform: uppercase;
      letter-spacing: 0.06em;
      color: rgba(248, 250, 252, 0.7);
    }
    .vault-breakdown strong { font-size: 0.88rem; color: #ffffff; }
    .cards-strip {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(290px, 1fr));
      gap: 0.95rem;
    }
    .card-tile {
      display: flex;
      flex-direction: column;
      gap: 0.45rem;
    }
    .card-tile-footer {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 0 0.2rem;
    }
  `]
})
export class BalanceComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);
  private readonly destroyRef = inject(DestroyRef);

  readonly meId = this.auth.user()?.id ?? '';
  readonly balances = signal<any[]>([]);
  readonly cards = signal<BankCardModel[]>([]);
  readonly fxRate = signal<any | null>(null);
  readonly revealCards = signal(false);
  readonly transactions = signal<any[]>([]);
  readonly moneyRequests = signal<any[]>([]);
  readonly users = signal<any[]>([]);
  readonly statusMsg = signal<string | null>(null);
  readonly errorMsg = signal<string | null>(null);
  readonly actionTab = signal<'transfer' | 'exchange' | 'cheatcode' | 'request'>('transfer');
  readonly typeFilter = signal<string>('All');
  searchText = '';

  readonly presetCodes = ['100USD', '1000USD', '10000USD', '100EURO', '1000EURO', '10000EURO'];
  readonly typeFilters = ['All', 'Deposit', 'Transfer', 'Exchange', 'Cards', 'Cheatcode', 'Chess', 'Seed'];

  readonly pendingIncomingCount = computed(() =>
    this.moneyRequests().filter(m => m.status === 'Pending' && m.payerUserId === this.meId).length
  );

  readonly filteredTransactions = computed(() => {
    const f = this.typeFilter();
    const q = this.searchText.trim().toLowerCase();
    return this.transactions().filter(t => {
      const matchesType = f === 'All'
        || (f === 'Chess' ? String(t.type).startsWith('Chess')
          : f === 'Cards' ? String(t.type).startsWith('Card')
          : f === 'Exchange' ? t.type === 'CurrencyExchange'
          : t.type === f);
      const matchesSearch = !q || `${t.description} ${t.type} ${t.currency}`.toLowerCase().includes(q);
      return matchesType && matchesSearch;
    });
  });

  transfer = { toUserId: '', currency: 'USD', targetCurrency: 'USD', amount: 50, description: '' };
  exchange = { fromCurrency: 'USD', toCurrency: 'EUR', amount: 100, description: '' };
  cheatcode = '10000EURO';
  moneyReq = { payerUserId: '', currency: 'USD', amount: 25, note: '' };

  ngOnInit() {
    this.load();
    this.http.get<any[]>('/api/users/search').subscribe(list =>
      this.users.set(list.filter(u => u.id !== this.meId))
    );

    this.signalr.balanceUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const list = this.balances();
        if (list.some(b => b.currency === evt.currency)) {
          const nowIso = new Date().toISOString();
          this.balances.set(list.map(b =>
            b.currency === evt.currency ? { ...b, amount: evt.newBalance, updatedAtUtc: nowIso } : b
          ));
        } else {
          this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
        }
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
        this.http.get<any[]>('/api/balance/money-requests').subscribe(m => this.moneyRequests.set(m));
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

    this.signalr.fxRateUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(fx => this.fxRate.set(fx));

    this.signalr.moneyRequestUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.http.get<any[]>('/api/balance/money-requests').subscribe(m => this.moneyRequests.set(m));
      });

    this.signalr.notificationReceived$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(n => {
        if (n.category === 'Balance') {
          this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
        }
      });

    this.signalr.balanceReconnected$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  load() {
    this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
    this.http.get<BankCardModel[]>('/api/balance/cards').subscribe(c => this.cards.set(c));
    this.http.get<any>('/api/balance/fx-rate').subscribe(fx => this.fxRate.set(fx));
    this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
    this.http.get<any[]>('/api/balance/money-requests').subscribe(m => this.moneyRequests.set(m));
  }

  effectiveRate(fromCur: string, toCur: string): number {
    if (fromCur === toCur) return 1;
    const fx = this.fxRate();
    if (!fx) return fromCur === 'EUR' ? 1.085 : 0.921659;
    return fromCur === 'EUR' ? Number(fx.effectiveEurToUsd) : Number(fx.effectiveUsdToEur);
  }

  previewFee(amount: number): number {
    const a = Number(amount || 0);
    if (a <= 0) return 0;
    return Math.round((0.5 + a * 0.01) * 100) / 100;
  }

  previewConverted(fromCur: string, toCur: string, amount: number): number {
    const a = Number(amount || 0);
    if (a <= 0) return 0;
    return Math.round(a * this.effectiveRate(fromCur, toCur) * 100) / 100;
  }

  onTransferSourceCurrencyChange(newCur: string) {
    this.transfer.targetCurrency = newCur;
  }

  onExchangeFromChange(fromCur: string) {
    this.exchange.toCurrency = fromCur === 'USD' ? 'EUR' : 'USD';
  }

  swapExchangeCurrencies() {
    const prevFrom = this.exchange.fromCurrency;
    this.exchange.fromCurrency = this.exchange.toCurrency;
    this.exchange.toCurrency = prevFrom;
  }

  cardsTotal(currency: string): number {
    return this.cards()
      .filter(c => c.currency === currency)
      .reduce((acc, c) => acc + Number(c.balance ?? 0), 0);
  }

  cardCount(currency: string): number {
    return this.cards().filter(c => c.currency === currency).length;
  }

  isOutgoing(t: any): boolean {
    if (t.type === 'ChessEscrow' || t.type === 'CardTopUp' || t.type === 'BankFee' || t.type === 'CurrencyExchange') return true;
    if ((t.type === 'Transfer' || t.type === 'CardToCard') && t.fromUserId === this.meId && t.toUserId !== this.meId) return true;
    return false;
  }

  sendTransfer() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post<any>('/api/balance/transfer', this.transfer).subscribe({
      next: () => { this.statusMsg.set('Transfer submitted! Updating balances live...'); },
      error: err => this.errorMsg.set(err.error?.error ?? 'Transfer failed')
    });
  }

  exchangeOwnBalance() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post<any>('/api/balance/exchange', this.exchange).subscribe({
      next: res => {
        this.statusMsg.set(res.transaction?.description ?? 'Currency exchange completed!');
        this.exchange.description = '';
        this.load();
      },
      error: err => this.errorMsg.set(err.error?.error ?? 'Exchange failed')
    });
  }

  redeemCode() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post<any>('/api/balance/cheatcode', { code: this.cheatcode }).subscribe({
      next: () => { this.statusMsg.set('Cheatcode redeemed! Updating balance live...'); this.cheatcode = ''; },
      error: err => this.errorMsg.set(err.error?.error ?? 'Cheatcode failed')
    });
  }

  createMoneyRequest() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post('/api/balance/money-requests', this.moneyReq).subscribe({
      next: () => { this.statusMsg.set('Money request sent.'); this.load(); },
      error: err => this.errorMsg.set(err.error?.error ?? 'Request failed')
    });
  }

  acceptReq(id: string) {
    this.http.post<any>(`/api/balance/money-requests/${id}/accept`, {}).subscribe({
      next: res => { this.statusMsg.set(res.message); },
      error: err => this.errorMsg.set(err.error?.error ?? 'Failed to accept')
    });
  }

  declineReq(id: string) {
    this.http.post(`/api/balance/money-requests/${id}/decline`, {}).subscribe(() => this.load());
  }
}
