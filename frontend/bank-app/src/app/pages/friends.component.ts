import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';

@Component({
  selector: 'app-friends',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Friends &amp; Live Presence</h1>
        <p class="muted" style="margin:0">Challenge friends to staked chess, open private chats, or connect with new players.</p>
      </div>
    </div>

    <div class="alert ok" *ngIf="msg()">{{ msg() }}</div>
    <div class="alert error" *ngIf="err()">{{ err() }}</div>

    <div class="grid-2" style="margin-bottom:1.25rem">
      <section class="card">
        <h2>My Friends ({{ friends().length }})</h2>
        <div class="person-list">
          <div *ngFor="let f of friends()" class="person-row">
            <div class="row" style="min-width:0;flex:1">
              <div class="avatar">{{ initialsOf(f.friendUserId) }}</div>
              <div style="min-width:0">
                <div class="row" style="gap:0.45rem">
                  <strong>{{ displayNameOf(f.friendUserId) }}</strong>
                  <span [class]="isOnline(f.friendUserId, f.isOnline) ? 'dot-online' : 'dot-offline'"
                        [title]="isOnline(f.friendUserId, f.isOnline) ? 'Online' : 'Offline'"></span>
                </div>
                <div class="muted" style="font-size:0.78rem">
                  {{ isOnline(f.friendUserId, f.isOnline) ? 'Online now' : 'Offline' }}
                </div>
              </div>
            </div>
            <div class="row">
              <button type="button" class="sm btn-gold" (click)="challengeChess(f.friendUserId)">♞ $25 Match</button>
              <button type="button" class="sm" (click)="openChat(f.friendUserId)">💬 Chat</button>
              <button type="button" class="sm danger" (click)="removeFriend(f.friendshipId)">Remove</button>
            </div>
          </div>
          <p class="muted" *ngIf="friends().length === 0">No friends yet. Search players below to connect.</p>
        </div>
      </section>

      <section class="card">
        <h2>Pending Friend Requests ({{ requests().length }})</h2>
        <div class="person-list">
          <div *ngFor="let r of requests()" class="person-row">
            <div class="row">
              <div class="avatar">{{ initialsOf(r.addresseeId === meId ? r.requesterId : r.addresseeId) }}</div>
              <div>
                <div *ngIf="r.addresseeId === meId">Incoming from <strong>{{ displayNameOf(r.requesterId) }}</strong></div>
                <div *ngIf="r.requesterId === meId">Outgoing to <strong>{{ displayNameOf(r.addresseeId) }}</strong></div>
                <div class="muted" style="font-size:0.78rem">{{ r.createdAtUtc | date:'MMM d, HH:mm' }}</div>
              </div>
            </div>
            <div class="row" *ngIf="r.addresseeId === meId">
              <button type="button" class="sm btn-emerald" (click)="accept(r.id)">Accept</button>
              <button type="button" class="sm danger" (click)="decline(r.id)">Decline</button>
            </div>
            <span class="badge warn" *ngIf="r.requesterId === meId">Pending</span>
          </div>
          <p class="muted" *ngIf="requests().length === 0">No pending requests.</p>
        </div>
      </section>
    </div>

    <section class="card">
      <h2>Discover Players</h2>
      <search>
        <form (ngSubmit)="searchUsers()" class="row" style="margin-bottom:1rem">
          <input name="q" [(ngModel)]="query" placeholder="Search by username, name, or email..." style="flex:1">
          <button type="submit" class="btn-gold">Search Directory</button>
        </form>
      </search>
      <div class="grid-3">
        <div *ngFor="let u of searchResults()" class="person-row">
          <div class="row" style="min-width:0;flex:1">
            <div class="avatar">{{ (u.firstName?.[0] || '') + (u.lastName?.[0] || '') }}</div>
            <div style="min-width:0">
              <div style="font-weight:700">&#64;{{ u.username }}</div>
              <div class="muted" style="font-size:0.8rem;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">
                {{ u.firstName }} {{ u.lastName }}
              </div>
            </div>
          </div>
          <button type="button" class="sm btn-gold" (click)="sendRequest(u.id)">+ Add</button>
        </div>
      </div>
    </section>
  `,
  styles: [`
    .person-list { display: flex; flex-direction: column; gap: 0.6rem; }
    .person-row {
      display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 0.75rem;
      padding: 0.75rem; border-radius: 12px; background: var(--bg-elevated); border: 1px solid var(--border);
    }
  `]
})
export class FriendsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);
  private readonly router = inject(Router);

  readonly meId = this.auth.user()?.id ?? '';
  readonly friends = signal<any[]>([]);
  readonly requests = signal<any[]>([]);
  readonly searchResults = signal<any[]>([]);
  readonly userMap = signal<Record<string, any>>({});
  readonly msg = signal<string | null>(null);
  readonly err = signal<string | null>(null);
  query = '';

  ngOnInit() {
    this.load();
    this.searchUsers();
    this.signalr.presenceChanged$.subscribe(() => this.load());
  }

  load() {
    this.http.get<any[]>('/api/friends').subscribe(f => this.friends.set(f));
    this.http.get<any[]>('/api/friends/requests').subscribe(r => this.requests.set(r));
  }

  searchUsers() {
    const qs = this.query ? `?q=${encodeURIComponent(this.query)}` : '';
    this.http.get<any[]>(`/api/users/search${qs}`).subscribe(list => {
      const map = { ...this.userMap() };
      for (const u of list) map[u.id] = u;
      this.userMap.set(map);
      this.searchResults.set(list.filter(u => u.id !== this.meId));
    });
  }

  displayNameOf(id: string): string {
    const u = this.userMap()[id];
    return u ? `@${u.username} (${u.firstName} ${u.lastName})` : id.slice(0, 8);
  }

  initialsOf(id: string): string {
    const u = this.userMap()[id];
    return u ? `${u.firstName?.[0] ?? ''}${u.lastName?.[0] ?? ''}`.toUpperCase() || u.username.slice(0, 2).toUpperCase() : 'CB';
  }

  isOnline(userId: string, apiOnline: boolean): boolean {
    return apiOnline || this.signalr.onlineUserIds().has(userId);
  }

  sendRequest(addresseeId: string) {
    this.msg.set(null); this.err.set(null);
    this.http.post('/api/friends/request', { addresseeId }).subscribe({
      next: () => { this.msg.set('Friend request sent.'); this.load(); },
      error: e => this.err.set(e.error?.error ?? 'Failed to send request')
    });
  }

  accept(id: string) {
    this.http.post(`/api/friends/${id}/accept`, {}).subscribe(() => { this.msg.set('Friend added!'); this.load(); });
  }

  decline(id: string) {
    this.http.post(`/api/friends/${id}/decline`, {}).subscribe(() => this.load());
  }

  removeFriend(id: string) {
    this.http.delete(`/api/friends/${id}`).subscribe(() => this.load());
  }

  openChat(targetUserId: string) {
    const targetUsername = this.userMap()[targetUserId]?.username ?? '';
    this.http.post('/api/chat/rooms/direct', { targetUserId, targetUsername }).subscribe(() => {
      this.router.navigateByUrl('/chat');
    });
  }

  challengeChess(friendId: string) {
    this.http.post<any>('/api/chess/games', {
      roomName: `Match vs ${this.userMap()[friendId]?.username ?? 'Friend'}`,
      currency: 'USD',
      stakeAmount: 25,
      initialTimeSeconds: 300,
      incrementSeconds: 2,
      invitedUserId: friendId
    }).subscribe(() => this.router.navigateByUrl('/chess'));
  }
}
