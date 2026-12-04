import { Component, DestroyRef, ElementRef, OnInit, ViewChild, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { auditTime } from 'rxjs';
import { AdminAuthService } from '../core/admin-auth.service';

@Component({
  selector: 'app-admin-users',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <h1>User Management</h1>
    <search>
      <form (ngSubmit)="load()" class="row" style="margin-bottom:1rem">
        <input name="q" [(ngModel)]="q" placeholder="Filter by username, name, email" style="flex:1">
        <button type="submit" class="primary">Search</button>
      </form>
    </search>

    <section class="card">
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Registered users">
        <table>
          <thead><tr><th>Username</th><th>Name</th><th>Email</th><th>Role</th><th>Verified</th><th>Status</th><th>Actions</th></tr></thead>
          <tbody>
            <tr *ngFor="let u of users()">
              <td data-label="Username">&#64;{{ u.username }}</td>
              <td data-label="Name">{{ u.firstName }} {{ u.lastName }}</td>
              <td data-label="Email">{{ u.email }}</td>
              <td data-label="Role">{{ u.role }}</td>
              <td data-label="Verified"><span class="badge" [class.ok]="u.isVerified" [class.warn]="!u.isVerified">{{ u.verificationStatus }}</span></td>
              <td data-label="Status"><span class="badge" [class.ok]="u.isActive" [class.bad]="!u.isActive">{{ u.isActive ? 'Active' : 'Disabled' }}</span></td>
              <td data-label="Actions">
                <div class="row">
                  <button type="button" class="sm" (click)="inspectUser(u.id)">Inspect</button>
                  <button type="button" class="sm" [class.danger]="u.isActive" (click)="toggleActive(u)">
                    {{ u.isActive ? 'Disable' : 'Enable' }}
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <dialog #userDialog aria-labelledby="dlg-user-title">
      <ng-container *ngIf="overview() as ov">
        <h1 id="dlg-user-title" style="margin-top:0">&#64;{{ ov.user?.username }} Overview</h1>
        <p>{{ ov.user?.firstName }} {{ ov.user?.lastName }} · {{ ov.user?.email }} · {{ ov.user?.phone }}</p>
        <p class="muted">{{ ov.user?.address }} · DOB: {{ ov.user?.dateOfBirth }}</p>
        <h3>Balances</h3>
        <div class="row" style="margin-bottom:1rem">
          <span class="badge ok" *ngFor="let b of ov.balances">{{ b.amount | number:'1.2-2' }} {{ b.currency }}</span>
        </div>
        <h3>Recent Transactions ({{ ov.transactions?.length ?? 0 }})</h3>
        <ul>
          <li *ngFor="let t of ov.transactions?.slice(0, 8)">{{ t.type }}: {{ t.amount }} {{ t.currency }} ({{ t.status }})</li>
        </ul>
        <form method="dialog" style="margin-top:1rem">
          <button autofocus>Close</button>
        </form>
      </ng-container>
    </dialog>
  `
})
export class AdminUsersComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AdminAuthService);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('userDialog') userDialog!: ElementRef<HTMLDialogElement>;

  readonly users = signal<any[]>([]);
  readonly overview = signal<any | null>(null);
  q = '';

  ngOnInit() {
    this.load();
    this.auth.balanceActivity$
      .pipe(auditTime(200), takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const ov = this.overview();
        if (this.userDialog?.nativeElement?.open && ov?.user?.id && (!evt.userId || evt.userId === ov.user.id)) {
          this.http.get<any>(`/api/admin/users/${ov.user.id}/overview`).subscribe(next => this.overview.set(next));
        }
      });
  }

  load() {
    const qs = this.q ? `?q=${encodeURIComponent(this.q)}` : '';
    this.http.get<any[]>(`/api/admin/users${qs}`).subscribe(u => this.users.set(u));
  }

  inspectUser(id: string) {
    this.http.get<any>(`/api/admin/users/${id}/overview`).subscribe(ov => {
      this.overview.set(ov);
      this.userDialog.nativeElement.showModal();
    });
  }

  toggleActive(u: any) {
    this.http.patch(`/api/admin/users/${u.id}/status`, { isActive: !u.isActive }).subscribe(() => this.load());
  }
}
