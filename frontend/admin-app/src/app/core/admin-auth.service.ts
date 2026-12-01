import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { tap } from 'rxjs';
import * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class AdminAuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly tokenKey = 'chessbank_admin_token';
  private readonly userKey = 'chessbank_admin_profile';

  readonly token = signal<string | null>(localStorage.getItem(this.tokenKey));
  readonly user = signal<any | null>(this.readUser());
  readonly isAdmin = computed(() => !!this.token() && this.user()?.role === 'Admin');
  readonly auditEvent$ = new Subject<any>();
  private hub?: signalR.HubConnection;

  private readUser() {
    const raw = localStorage.getItem(this.userKey);
    try { return raw ? JSON.parse(raw) : null; } catch { return null; }
  }

  login(usernameOrEmail: string, password: string) {
    return this.http.post<any>('/api/auth/login', { usernameOrEmail, password }).pipe(
      tap(res => {
        if (res.user?.role !== 'Admin') {
          throw new Error('Admin role required.');
        }
        localStorage.setItem(this.tokenKey, res.token);
        localStorage.setItem(this.userKey, JSON.stringify(res.user));
        this.token.set(res.token);
        this.user.set(res.user);
      })
    );
  }

  startHub() {
    if (this.hub || !this.token()) return;
    this.hub = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/admin', { accessTokenFactory: () => this.token() ?? '' })
      .withAutomaticReconnect()
      .build();
    this.hub.on('AuditEvent', evt => this.auditEvent$.next(evt));
    this.hub.start().catch(() => {});
  }

  logout() {
    this.hub?.stop().catch(() => {});
    this.hub = undefined;
    localStorage.removeItem(this.tokenKey);
    localStorage.removeItem(this.userKey);
    this.token.set(null);
    this.user.set(null);
    this.router.navigateByUrl('/login');
  }
}
