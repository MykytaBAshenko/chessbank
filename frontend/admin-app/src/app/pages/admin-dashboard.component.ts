import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { auditTime } from 'rxjs';
import { AdminAuthService } from '../core/admin-auth.service';

@Component({
  selector: 'app-admin-dashboard',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Operations Dashboard</h1>
        <p class="muted" style="margin:0">Live platform telemetry, liquidity totals, and real-time admin audit feed.</p>
      </div>
      <div class="row">
        <span class="badge" [class.ok]="auth.balanceHubConnected()" [class.warn]="!auth.balanceHubConnected()">
          {{ auth.balanceHubConnected() ? '● Live' : '○ Connecting' }}
        </span>
        <button type="button" class="sm primary" (click)="load()">↻ Refresh Telemetry</button>
      </div>
    </div>

    <div class="grid-4" style="margin-bottom:1.25rem" *ngIf="data() as d">
      <div class="card kpi kpi-purple">
        <div class="muted kpi-lbl">Registered Users</div>
        <div class="kpi-val mono">{{ d.totalUsers }}</div>
      </div>
      <div class="card kpi kpi-green">
        <div class="muted kpi-lbl">Online Now</div>
        <div class="kpi-val mono">{{ d.onlineUsers }}</div>
      </div>
      <div class="card kpi kpi-green">
        <div class="muted kpi-lbl">Total USD Liquidity</div>
        <div class="kpi-val mono">\${{ (d.balanceSummary?.totalUsd ?? 0) | number:'1.2-2' }}</div>
      </div>
      <div class="card kpi kpi-purple">
        <div class="muted kpi-lbl">Total EUR Liquidity</div>
        <div class="kpi-val mono">€{{ (d.balanceSummary?.totalEur ?? 0) | number:'1.2-2' }}</div>
      </div>
      <div class="card kpi">
        <div class="muted kpi-lbl">Transactions</div>
        <div class="kpi-val mono">{{ d.balanceSummary?.transactionCount ?? 0 }}</div>
      </div>
      <div class="card kpi kpi-gold">
        <div class="muted kpi-lbl">Pending KYC</div>
        <div class="kpi-val mono">{{ d.pendingVerifications }}</div>
      </div>
      <div class="card kpi kpi-gold">
        <div class="muted kpi-lbl">Active / Open Chess</div>
        <div class="kpi-val mono">{{ d.activeGames }}</div>
      </div>
      <div class="card kpi" [class.kpi-red]="d.failedEmails > 0">
        <div class="muted kpi-lbl">Failed Emails</div>
        <div class="kpi-val mono">{{ d.failedEmails }}</div>
      </div>
      <div class="card kpi kpi-gold">
        <div class="muted kpi-lbl">Bank Treasury (USD)</div>
        <div class="kpi-val mono">\${{ (d.balanceSummary?.treasuryUsd ?? 0) | number:'1.2-2' }}</div>
      </div>
      <div class="card kpi kpi-gold">
        <div class="muted kpi-lbl">Bank Treasury (EUR)</div>
        <div class="kpi-val mono">€{{ (d.balanceSummary?.treasuryEur ?? 0) | number:'1.2-2' }}</div>
      </div>
      <div class="card kpi kpi-purple">
        <div class="muted kpi-lbl">FX Rate (1 EUR → USD)</div>
        <div class="kpi-val mono">{{ (d.balanceSummary?.effectiveEurToUsd ?? 1.085) | number:'1.4-4' }}</div>
        <div class="muted" style="font-size:0.75rem">Mode: {{ d.balanceSummary?.fxMode ?? 'Live' }}</div>
      </div>
    </div>

    <section class="card">
      <h2 style="margin-top:0">Live Administrative Audit Stream</h2>
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Recent audit logs">
        <table>
          <thead><tr><th>Time</th><th>Admin</th><th>Action</th><th>Target</th><th>Details</th></tr></thead>
          <tbody>
            <tr *ngFor="let a of auditLogs()">
              <td data-label="Time" class="mono muted">{{ a.createdAtUtc | date:'MMM d, HH:mm:ss' }}</td>
              <td data-label="Admin"><strong>{{ a.adminUsername }}</strong></td>
              <td data-label="Action"><span class="badge warn">{{ a.action }}</span></td>
              <td data-label="Target">{{ a.targetType }} ({{ a.targetId }})</td>
              <td data-label="Details"><code class="mono" style="font-size:0.8rem">{{ a.details }}</code></td>
            </tr>
            <tr *ngIf="auditLogs().length === 0"><td colspan="5" class="muted">No admin actions recorded yet.</td></tr>
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: [`
    .kpi { border-top: 3px solid var(--border-strong); }
    .kpi-purple { border-top-color: var(--accent); }
    .kpi-green { border-top-color: var(--emerald); }
    .kpi-gold { border-top-color: var(--gold); }
    .kpi-red { border-top-color: var(--danger); }
    .kpi-lbl { font-size: 0.76rem; font-weight: 700; text-transform: uppercase; letter-spacing: 0.06em; }
    .kpi-val { font-size: 1.75rem; font-weight: 800; margin-top: 0.3rem; }
  `]
})
export class AdminDashboardComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly auth = inject(AdminAuthService);
  private readonly destroyRef = inject(DestroyRef);
  readonly data = signal<any | null>(null);
  readonly auditLogs = signal<any[]>([]);

  ngOnInit() {
    this.load();

    this.auth.auditEvent$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        this.auditLogs.update(list => [evt, ...list].slice(0, 20));
      });

    this.auth.treasuryUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const current = this.data();
        if (!current?.balanceSummary) return;
        this.data.set({
          ...current,
          balanceSummary: {
            ...current.balanceSummary,
            treasuryUsd: evt.currency === 'USD' ? evt.newCommissionBalance : current.balanceSummary.treasuryUsd,
            treasuryEur: evt.currency === 'EUR' ? evt.newCommissionBalance : current.balanceSummary.treasuryEur
          }
        });
      });

    this.auth.fxRateUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(fx => {
        const current = this.data();
        if (!current?.balanceSummary) return;
        this.data.set({
          ...current,
          balanceSummary: {
            ...current.balanceSummary,
            effectiveEurToUsd: fx.effectiveEurToUsd,
            fxMode: fx.mode
          }
        });
      });

    this.auth.balanceActivity$
      .pipe(auditTime(150), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());

    this.auth.balanceReconnected$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  load() {
    this.http.get<any>('/api/admin/dashboard').subscribe(d => {
      this.data.set(d);
      this.auditLogs.set(d.recentAudit ?? []);
    });
  }
}
