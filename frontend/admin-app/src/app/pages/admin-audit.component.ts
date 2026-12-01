import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';

@Component({
  selector: 'app-admin-audit',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Notifications &amp; Audit Logs</h1>
        <p class="muted" style="margin:0">Full administrative audit trail and outbound notification / SMTP delivery telemetry.</p>
      </div>
      <div class="row">
        <a href="http://localhost:8025" target="_blank" rel="noopener"><button type="button" class="sm">Mailpit (:8025)</button></a>
        <a href="http://localhost:8085" target="_blank" rel="noopener"><button type="button" class="sm">Kafka UI (:8085)</button></a>
        <button type="button" class="sm primary" (click)="load()">Refresh</button>
      </div>
    </div>

    <section class="card" style="margin-bottom:1.15rem">
      <h2>Admin Audit Logs</h2>
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Audit logs">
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
            <tr *ngIf="auditLogs().length === 0"><td colspan="5" class="muted">No audit entries yet.</td></tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="card">
      <h2>System Notifications &amp; Email Deliveries</h2>
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Notifications">
        <table>
          <thead><tr><th>Time</th><th>Category</th><th>Title</th><th>Message</th><th>Delivery</th></tr></thead>
          <tbody>
            <tr *ngFor="let n of notifications()">
              <td data-label="Time" class="mono muted">{{ n.createdAtUtc | date:'MMM d, HH:mm' }}</td>
              <td data-label="Category"><span class="badge">{{ n.category }}</span></td>
              <td data-label="Title"><strong>{{ n.title }}</strong></td>
              <td data-label="Message">{{ n.message }}</td>
              <td data-label="Delivery">
                <span class="badge" [class.ok]="n.emailSent" [class.bad]="!!n.emailError" [class.warn]="n.isCritical && !n.emailSent && !n.emailError">
                  {{ n.emailSent ? 'Email Sent' : (n.emailError ? 'Email Error' : (n.isCritical ? 'Pending' : 'In-App')) }}
                </span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  `
})
export class AdminAuditComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly auditLogs = signal<any[]>([]);
  readonly notifications = signal<any[]>([]);

  ngOnInit() { this.load(); }
  load() {
    this.http.get<any[]>('/api/admin/audit-logs').subscribe(a => this.auditLogs.set(a));
    this.http.get<any[]>('/api/admin/notifications').subscribe(n => this.notifications.set(n));
  }
}
