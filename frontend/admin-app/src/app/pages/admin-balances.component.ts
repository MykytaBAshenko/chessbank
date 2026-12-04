import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { auditTime } from 'rxjs';
import { AdminAuthService } from '../core/admin-auth.service';

@Component({
  selector: 'app-admin-balances',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1rem">
      <h1 style="margin:0">Balances, FX Rates &amp; Bank Treasury</h1>
      <span class="badge" [class.ok]="auth.balanceHubConnected()" [class.warn]="!auth.balanceHubConnected()">
        {{ auth.balanceHubConnected() ? '● Live' : '○ Connecting' }}
      </span>
    </div>
    <div class="alert ok" *ngIf="msg()">{{ msg() }}</div>
    <div class="alert warn" *ngIf="errMsg()">{{ errMsg() }}</div>

    <!-- Bank Commission Treasury & FX Exchange Rate Control -->
    <div class="grid-2" style="margin-bottom:1rem">
      <section class="card">
        <div class="between" style="margin-bottom:0.75rem">
          <div>
            <h2 style="margin:0">Bank Commission Treasury</h2>
            <p class="muted" style="margin:0.15rem 0 0;font-size:0.84rem">
              Accumulates <strong>0.50 + 1%</strong> from cross-currency transfers &amp; chess match wins.
            </p>
          </div>
          <span class="badge ok">0.50 + 1%</span>
        </div>

        <div class="grid-2" *ngIf="treasury() as tr">
          <div style="padding:0.85rem;border-radius:12px;background:var(--bg-elevated);border:1px solid var(--border)">
            <div class="muted" style="font-size:0.74rem;font-weight:700;text-transform:uppercase">USD Commission Balance</div>
            <div class="mono" style="font-size:1.55rem;font-weight:800;margin-top:0.2rem">\${{ tr.usdCommissionBalance | number:'1.2-2' }}</div>
            <div class="muted" style="font-size:0.78rem">{{ tr.usdFeeCount }} fee event(s)</div>
          </div>
          <div style="padding:0.85rem;border-radius:12px;background:var(--bg-elevated);border:1px solid var(--border)">
            <div class="muted" style="font-size:0.74rem;font-weight:700;text-transform:uppercase">EUR Commission Balance</div>
            <div class="mono" style="font-size:1.55rem;font-weight:800;margin-top:0.2rem">€{{ tr.eurCommissionBalance | number:'1.2-2' }}</div>
            <div class="muted" style="font-size:0.78rem">{{ tr.eurFeeCount }} fee event(s)</div>
          </div>
        </div>

        <div style="margin-top:0.75rem" *ngIf="treasury()?.recentFees?.length">
          <div class="muted" style="font-size:0.76rem;font-weight:700;text-transform:uppercase;margin-bottom:0.35rem">Recent Commissions</div>
          <div *ngFor="let f of treasury().recentFees.slice(0, 5)" class="between" style="padding:0.35rem 0;border-bottom:1px solid var(--border);font-size:0.84rem">
            <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:70%">{{ f.description }}</span>
            <strong class="mono" style="color:var(--emerald)">+{{ f.amount | number:'1.2-2' }} {{ f.currency }}</strong>
          </div>
        </div>
      </section>

      <section class="card">
        <div class="between" style="margin-bottom:0.75rem">
          <div>
            <h2 style="margin:0">FX Exchange Rate Control (EUR ↔ USD)</h2>
            <p class="muted" style="margin:0.15rem 0 0;font-size:0.84rem">
              Uses live market rates or an admin manual override.
            </p>
          </div>
          <button type="button" class="sm" (click)="refreshLiveFx()">↻ Refresh Live Rate</button>
        </div>

        <div *ngIf="fxRate() as fx" style="padding:0.8rem;border-radius:12px;background:var(--bg-elevated);border:1px solid var(--border);margin-bottom:0.85rem">
          <div class="between">
            <div>
              <span class="badge" [class.ok]="fx.mode === 'Live'" [class.warn]="fx.mode === 'Manual'">{{ fx.mode }}</span>
              <strong class="mono" style="margin-left:0.5rem">1 EUR = {{ fx.effectiveEurToUsd | number:'1.4-4' }} USD</strong>
            </div>
            <span class="mono muted" style="font-size:0.82rem">1 USD = {{ fx.effectiveUsdToEur | number:'1.4-4' }} EUR</span>
          </div>
          <div class="muted" style="font-size:0.78rem;margin-top:0.35rem">
            Live feed ({{ fx.liveSource }}): <strong>{{ fx.liveEurToUsd | number:'1.4-4' }}</strong>
            <span *ngIf="fx.lastFetchedAtUtc"> · Fetched {{ fx.lastFetchedAtUtc | date:'short' }}</span>
          </div>
        </div>

        <form (ngSubmit)="saveFxRate()">
          <div class="row">
            <div class="field" style="flex:1">
              <label for="fx-mode">Pricing Mode</label>
              <select id="fx-mode" name="fxMode" [(ngModel)]="fxForm.mode">
                <option value="Live">Live Market Rate</option>
                <option value="Manual">Manual Override</option>
              </select>
            </div>
            <div class="field" style="flex:1">
              <label for="fx-manual">Manual Rate (1 EUR = ? USD)</label>
              <input id="fx-manual" name="manualEurToUsd" type="number" step="0.0001" min="0.01" max="100"
                     [(ngModel)]="fxForm.manualEurToUsd" [disabled]="fxForm.mode !== 'Manual'" required>
            </div>
          </div>
          <button type="submit" class="primary">Save Exchange Rate</button>
        </form>
      </section>
    </div>

    <div class="grid-2" style="margin-bottom:1rem">
      <section class="card">
        <h2>Manual Balance Adjustment</h2>
        <form (ngSubmit)="adjustBalance()">
          <div class="field">
            <label for="adj-u">Target User</label>
            <select id="adj-u" name="userId" [(ngModel)]="adjust.userId" required>
              <option value="">-- Select User --</option>
              <option *ngFor="let u of users()" [value]="u.id">{{ u.username }} ({{ u.email }})</option>
            </select>
          </div>
          <div class="row">
            <div class="field" style="flex:1">
              <label for="adj-c">Currency</label>
              <select id="adj-c" name="currency" [(ngModel)]="adjust.currency">
                <option value="USD">USD</option>
                <option value="EUR">EUR</option>
              </select>
            </div>
            <div class="field" style="flex:1">
              <label for="adj-a">Delta Amount (+/-)</label>
              <input id="adj-a" name="deltaAmount" type="number" step="0.01" [(ngModel)]="adjust.deltaAmount" required>
            </div>
          </div>
          <div class="field">
            <label for="adj-r">Audit Reason</label>
            <input id="adj-r" name="reason" [(ngModel)]="adjust.reason" required>
          </div>
          <button type="submit" class="primary">Apply Adjustment</button>
        </form>
      </section>

      <section class="card">
        <h2>Manage Cheatcodes</h2>
        <form (ngSubmit)="createCheatcode()" class="row" style="margin-bottom:1rem">
          <input name="code" [(ngModel)]="newCode.code" placeholder="CODE e.g. 500USD" required style="flex:1">
          <select name="ccCur" [(ngModel)]="newCode.currency"><option value="USD">USD</option><option value="EUR">EUR</option></select>
          <input name="ccAmt" type="number" min="1" [(ngModel)]="newCode.amount" style="width:110px" required>
          <button type="submit" class="primary">Create</button>
        </form>
        <div *ngFor="let c of cheatcodes()" class="between" style="padding:0.45rem 0;border-bottom:1px solid var(--border)">
          <span><strong>{{ c.code }}</strong> — {{ c.amount }} {{ c.currency }}</span>
          <button type="button" class="sm" (click)="toggleCode(c)">{{ c.isActive ? 'Active (Disable)' : 'Disabled (Enable)' }}</button>
        </div>
      </section>
    </div>

    <section class="card">
      <div class="between" style="margin-bottom:0.75rem">
        <h2 style="margin:0">Global Transactions</h2>
        <button type="button" class="sm" (click)="load()">Refresh</button>
      </div>
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Global transactions">
        <table>
          <thead><tr><th>Date</th><th>Type</th><th>Amount</th><th>Status</th><th>From</th><th>To</th><th>Description</th></tr></thead>
          <tbody>
            <tr *ngFor="let t of transactions()">
              <td data-label="Date">{{ t.createdAtUtc | date:'short' }}</td>
              <td data-label="Type">{{ t.type }}</td>
              <td data-label="Amount">{{ t.amount | number:'1.2-2' }} {{ t.currency }}</td>
              <td data-label="Status"><span class="badge" [class.ok]="t.status === 'Completed'" [class.bad]="t.status === 'Rejected'">{{ t.status }}</span></td>
              <td data-label="From"><code>{{ t.fromUserId?.slice(0, 8) }}</code></td>
              <td data-label="To"><code>{{ t.toUserId?.slice(0, 8) || '-' }}</code></td>
              <td data-label="Description">{{ t.description }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  `
})
export class AdminBalancesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly auth = inject(AdminAuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly users = signal<any[]>([]);
  readonly cheatcodes = signal<any[]>([]);
  readonly transactions = signal<any[]>([]);
  readonly treasury = signal<any | null>(null);
  readonly fxRate = signal<any | null>(null);
  readonly msg = signal<string | null>(null);
  readonly errMsg = signal<string | null>(null);

  adjust = { userId: '', currency: 'USD', deltaAmount: 100, reason: 'Admin credit' };
  newCode = { code: '', currency: 'USD', amount: 500 };
  fxForm = { mode: 'Live', manualEurToUsd: 1.085 };

  ngOnInit() {
    this.http.get<any[]>('/api/admin/users').subscribe(u => this.users.set(u));
    this.load();

    this.auth.treasuryUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const cur = this.treasury();
        if (cur) {
          this.treasury.set({
            ...cur,
            usdCommissionBalance: evt.currency === 'USD' ? evt.newCommissionBalance : cur.usdCommissionBalance,
            eurCommissionBalance: evt.currency === 'EUR' ? evt.newCommissionBalance : cur.eurCommissionBalance,
            usdFeeCount: evt.currency === 'USD' ? evt.totalFeeTransactions : cur.usdFeeCount,
            eurFeeCount: evt.currency === 'EUR' ? evt.totalFeeTransactions : cur.eurFeeCount,
            lastUpdatedAtUtc: evt.updatedAtUtc
          });
        }
        this.http.get<any>('/api/admin/treasury').subscribe(tr => this.treasury.set(tr));
      });

    this.auth.fxRateUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(fx => {
        this.fxRate.set(fx);
        this.fxForm.mode = fx.mode;
        this.fxForm.manualEurToUsd = Number(fx.manualEurToUsd || fx.effectiveEurToUsd || 1.085);
      });

    this.auth.balanceActivity$
      .pipe(auditTime(150), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.http.get<any[]>('/api/admin/transactions').subscribe(t => this.transactions.set(t));
        this.http.get<any>('/api/admin/treasury').subscribe(tr => this.treasury.set(tr));
      });

    this.auth.balanceReconnected$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  load() {
    this.http.get<any[]>('/api/admin/cheatcodes').subscribe(c => this.cheatcodes.set(c));
    this.http.get<any[]>('/api/admin/transactions').subscribe(t => this.transactions.set(t));
    this.http.get<any>('/api/admin/treasury').subscribe(tr => this.treasury.set(tr));
    this.http.get<any>('/api/admin/fx-rate').subscribe(fx => {
      this.fxRate.set(fx);
      this.fxForm.mode = fx.mode;
      this.fxForm.manualEurToUsd = Number(fx.manualEurToUsd || fx.effectiveEurToUsd || 1.085);
    });
  }

  refreshLiveFx() {
    this.msg.set(null); this.errMsg.set(null);
    this.http.post<any>('/api/admin/fx-rate/refresh', {}).subscribe({
      next: fx => {
        this.fxRate.set(fx);
        this.msg.set(`Refreshed live rate from ${fx.liveSource}: 1 EUR = ${Number(fx.liveEurToUsd).toFixed(4)} USD`);
      },
      error: err => this.errMsg.set(err.error?.error ?? 'Failed to refresh live FX rate.')
    });
  }

  saveFxRate() {
    this.msg.set(null); this.errMsg.set(null);
    this.http.put<any>('/api/admin/fx-rate', this.fxForm).subscribe({
      next: fx => {
        this.fxRate.set(fx);
        this.msg.set(`FX rate updated (${fx.mode}): 1 EUR = ${Number(fx.effectiveEurToUsd).toFixed(4)} USD`);
      },
      error: err => this.errMsg.set(err.error?.error ?? 'Failed to update FX rate.')
    });
  }

  adjustBalance() {
    this.http.post<any>('/api/admin/balances/adjust', this.adjust).subscribe(res => {
      this.msg.set(res.message);
    });
  }

  createCheatcode() {
    this.http.post('/api/admin/cheatcodes', this.newCode).subscribe(() => {
      this.newCode.code = '';
      this.load();
    });
  }

  toggleCode(c: any) {
    this.http.patch(`/api/admin/cheatcodes/${c.id}`, { isActive: !c.isActive }).subscribe(() => this.load());
  }
}
