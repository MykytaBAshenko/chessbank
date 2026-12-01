import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';

@Component({
  selector: 'app-admin-balances',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <h1>Balances &amp; Cheatcodes</h1>
    <div class="alert ok" *ngIf="msg()">{{ msg() }}</div>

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
  readonly users = signal<any[]>([]);
  readonly cheatcodes = signal<any[]>([]);
  readonly transactions = signal<any[]>([]);
  readonly msg = signal<string | null>(null);

  adjust = { userId: '', currency: 'USD', deltaAmount: 100, reason: 'Admin credit' };
  newCode = { code: '', currency: 'USD', amount: 500 };

  ngOnInit() {
    this.http.get<any[]>('/api/admin/users').subscribe(u => this.users.set(u));
    this.load();
  }

  load() {
    this.http.get<any[]>('/api/admin/cheatcodes').subscribe(c => this.cheatcodes.set(c));
    this.http.get<any[]>('/api/admin/transactions').subscribe(t => this.transactions.set(t));
  }

  adjustBalance() {
    this.http.post<any>('/api/admin/balances/adjust', this.adjust).subscribe(res => {
      this.msg.set(res.message);
      setTimeout(() => this.load(), 700);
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
