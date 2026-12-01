import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';

@Component({
  selector: 'app-balance',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Wallets, Transfers &amp; Ledger</h1>
        <p class="muted" style="margin:0">Instant peer transfers, cheatcodes, and money requests.</p>
      </div>
      <div class="tabs" role="tablist">
        <button type="button" [class.active]="actionTab() === 'transfer'" (click)="actionTab.set('transfer')">Send Money</button>
        <button type="button" [class.active]="actionTab() === 'cheatcode'" (click)="actionTab.set('cheatcode')">Cheatcodes</button>
        <button type="button" [class.active]="actionTab() === 'request'" (click)="actionTab.set('request')">
          Requests <span *ngIf="pendingIncomingCount() > 0">({{ pendingIncomingCount() }})</span>
        </button>
      </div>
    </div>

    <div class="alert ok" role="status" *ngIf="statusMsg()">{{ statusMsg() }}</div>
    <div class="alert error" role="alert" *ngIf="errorMsg()">{{ errorMsg() }}</div>

    <!-- Dual Vault Cards -->
    <div class="grid-2" style="margin-bottom:1.25rem">
      <div class="vault-card" [ngClass]="b.currency.toLowerCase()" *ngFor="let b of balances()">
        <div class="between">
          <span class="vault-label">{{ b.currency }} Available Balance</span>
          <span class="mono" style="font-size:0.78rem;opacity:0.8">NON-NEGATIVE ESCROW GUARD</span>
        </div>
        <div class="vault-amount">{{ b.currency === 'USD' ? '$' : '€' }}{{ b.amount | number:'1.2-2' }}</div>
        <div class="vault-meta">
          <span>{{ b.currency }} Primary Wallet</span>
          <span class="mono">Updated {{ b.updatedAtUtc | date:'short' }}</span>
        </div>
      </div>
    </div>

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
            <label for="tr-cur">Currency</label>
            <select id="tr-cur" name="currency" [(ngModel)]="transfer.currency">
              <option value="USD">USD ($)</option>
              <option value="EUR">EUR (€)</option>
            </select>
          </div>
          <div class="field">
            <label for="tr-amt">Amount</label>
            <input id="tr-amt" name="amount" type="number" step="0.01" min="0.01" [(ngModel)]="transfer.amount" required>
          </div>
          <div class="field">
            <label for="tr-desc">Note</label>
            <input id="tr-desc" name="description" [(ngModel)]="transfer.description" placeholder="Optional reference">
          </div>
        </div>
        <button type="submit" class="btn-gold">Transfer Money</button>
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
  `
})
export class BalanceComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);

  readonly meId = this.auth.user()?.id ?? '';
  readonly balances = signal<any[]>([]);
  readonly transactions = signal<any[]>([]);
  readonly moneyRequests = signal<any[]>([]);
  readonly users = signal<any[]>([]);
  readonly statusMsg = signal<string | null>(null);
  readonly errorMsg = signal<string | null>(null);
  readonly actionTab = signal<'transfer' | 'cheatcode' | 'request'>('transfer');
  readonly typeFilter = signal<string>('All');
  searchText = '';

  readonly presetCodes = ['100USD', '1000USD', '10000USD', '100EURO', '1000EURO', '10000EURO'];
  readonly typeFilters = ['All', 'Transfer', 'Cheatcode', 'Chess', 'Seed'];

  readonly pendingIncomingCount = computed(() =>
    this.moneyRequests().filter(m => m.status === 'Pending' && m.payerUserId === this.meId).length
  );

  readonly filteredTransactions = computed(() => {
    const f = this.typeFilter();
    const q = this.searchText.trim().toLowerCase();
    return this.transactions().filter(t => {
      const matchesType = f === 'All' || (f === 'Chess' ? String(t.type).startsWith('Chess') : t.type === f);
      const matchesSearch = !q || `${t.description} ${t.type} ${t.currency}`.toLowerCase().includes(q);
      return matchesType && matchesSearch;
    });
  });

  transfer = { toUserId: '', currency: 'USD', amount: 50, description: '' };
  cheatcode = '10000EURO';
  moneyReq = { payerUserId: '', currency: 'USD', amount: 25, note: '' };

  ngOnInit() {
    this.load();
    this.http.get<any[]>('/api/users/search').subscribe(list =>
      this.users.set(list.filter(u => u.id !== this.meId))
    );
    this.signalr.balanceUpdated$.subscribe(() => this.load());
  }

  load() {
    this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
    this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
    this.http.get<any[]>('/api/balance/money-requests').subscribe(m => this.moneyRequests.set(m));
  }

  isOutgoing(t: any): boolean {
    if (t.type === 'ChessEscrow') return true;
    if (t.type === 'Transfer' && t.fromUserId === this.meId && t.toUserId !== this.meId) return true;
    return false;
  }

  sendTransfer() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post<any>('/api/balance/transfer', this.transfer).subscribe({
      next: () => { this.statusMsg.set('Transfer submitted! Updating balances...'); setTimeout(() => this.load(), 700); },
      error: err => this.errorMsg.set(err.error?.error ?? 'Transfer failed')
    });
  }

  redeemCode() {
    this.statusMsg.set(null); this.errorMsg.set(null);
    this.http.post<any>('/api/balance/cheatcode', { code: this.cheatcode }).subscribe({
      next: () => { this.statusMsg.set('Cheatcode redeemed! Updating balance...'); this.cheatcode = ''; setTimeout(() => this.load(), 700); },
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
      next: res => { this.statusMsg.set(res.message); setTimeout(() => this.load(), 700); },
      error: err => this.errorMsg.set(err.error?.error ?? 'Failed to accept')
    });
  }

  declineReq(id: string) {
    this.http.post(`/api/balance/money-requests/${id}/decline`, {}).subscribe(() => this.load());
  }
}
