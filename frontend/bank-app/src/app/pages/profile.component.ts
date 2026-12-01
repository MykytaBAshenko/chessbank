import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';

@Component({
  selector: 'app-profile',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <h1>Profile &amp; Notifications</h1>
    <div class="alert ok" *ngIf="msg()">{{ msg() }}</div>

    <div class="grid-2">
      <section class="card">
        <h2>Personal Information</h2>
        <form (ngSubmit)="saveProfile()">
          <div class="grid-2" style="gap:0.75rem">
            <div class="field">
              <label for="pf-fn">First Name</label>
              <input id="pf-fn" name="firstName" [(ngModel)]="form.firstName" required>
            </div>
            <div class="field">
              <label for="pf-ln">Last Name</label>
              <input id="pf-ln" name="lastName" [(ngModel)]="form.lastName" required>
            </div>
            <div class="field">
              <label for="pf-ph">Phone</label>
              <input id="pf-ph" name="phone" [(ngModel)]="form.phone" required>
            </div>
            <div class="field">
              <label for="pf-dob">Date of Birth</label>
              <input id="pf-dob" name="dateOfBirth" type="date" [(ngModel)]="form.dateOfBirth" required>
            </div>
          </div>
          <div class="field">
            <label for="pf-addr">Address</label>
            <textarea id="pf-addr" name="address" rows="2" [(ngModel)]="form.address" required></textarea>
          </div>
          <button type="submit" class="btn-gold">Save Profile Changes</button>
        </form>
      </section>

      <section class="card">
        <div class="between" style="margin-bottom:0.85rem">
          <h2 style="margin:0">Notification Inbox ({{ notifications().length }})</h2>
          <button type="button" class="sm" (click)="markAllRead()">Mark All Read</button>
        </div>
        <div style="display:flex;flex-direction:column;gap:0.6rem;max-height:520px;overflow-y:auto">
          <div *ngFor="let n of notifications()" class="card-subtle">
            <div class="between">
              <div class="row">
                <span class="badge info">{{ n.category }}</span>
                <strong>{{ n.title }}</strong>
              </div>
              <button type="button" class="sm" *ngIf="!n.isRead" (click)="markRead(n.id)">Mark read</button>
            </div>
            <div class="muted" style="font-size:0.88rem;margin:0.35rem 0">{{ n.message }}</div>
            <div class="muted" style="font-size:0.76rem">
              {{ n.createdAtUtc | date:'MMM d, HH:mm' }}
              <span *ngIf="n.emailSent" style="color:var(--emerald)"> · ✉ Email delivered</span>
            </div>
          </div>
          <p class="muted" *ngIf="notifications().length === 0">Inbox is empty.</p>
        </div>
      </section>
    </div>
  `
})
export class ProfileComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  readonly notifications = signal<any[]>([]);
  readonly msg = signal<string | null>(null);
  form = { firstName: '', lastName: '', phone: '', dateOfBirth: '', address: '' };

  ngOnInit() {
    const u = this.auth.user();
    if (u) {
      this.form = { firstName: u.firstName, lastName: u.lastName, phone: u.phone, dateOfBirth: u.dateOfBirth, address: u.address };
    }
    this.loadNotifications();
  }

  loadNotifications() {
    this.http.get<any[]>('/api/notifications').subscribe(n => this.notifications.set(n));
  }

  saveProfile() {
    this.http.put('/api/users/me', this.form).subscribe(() => {
      this.auth.refreshMe().subscribe();
      this.msg.set('Profile updated.');
    });
  }

  markRead(id: string) {
    this.http.post(`/api/notifications/${id}/read`, {}).subscribe(() => this.loadNotifications());
  }

  markAllRead() {
    this.http.post('/api/notifications/read-all', {}).subscribe(() => this.loadNotifications());
  }
}
