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
  readonly balanceHubConnected = signal(false);
  readonly auditEvent$ = new Subject<any>();
  readonly balanceActivity$ = new Subject<any>();
  readonly treasuryUpdated$ = new Subject<any>();
  readonly fxRateUpdated$ = new Subject<any>();
  readonly balanceReconnected$ = new Subject<void>();
  private hub?: signalR.HubConnection;
  private balanceHub?: signalR.HubConnection;
  private balanceRetryTimer?: ReturnType<typeof setTimeout>;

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
    if (!this.token()) return;

    if (!this.hub) {
      this.hub = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/admin', { accessTokenFactory: () => this.token() ?? '' })
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Warning)
        .build();
      this.hub.on('AuditEvent', evt => this.auditEvent$.next(evt));
      this.hub.start().catch(() => {});
    }

    if (!this.balanceHub) {
      this.balanceHub = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/balance', { accessTokenFactory: () => this.token() ?? '' })
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Warning)
        .build();
      this.balanceHub.on('AdminBalancesUpdated', evt => this.balanceActivity$.next(evt));
      this.balanceHub.on('TreasuryUpdated', evt => this.treasuryUpdated$.next(evt));
      this.balanceHub.on('FxRateUpdated', fx => this.fxRateUpdated$.next(fx));
      this.balanceHub.onreconnecting(() => this.balanceHubConnected.set(false));
      this.balanceHub.onreconnected(() => {
        this.balanceHubConnected.set(true);
        this.balanceReconnected$.next();
      });
      this.balanceHub.onclose(() => this.balanceHubConnected.set(false));
      this.startBalanceWithRetry(this.balanceHub);
    }
  }

  private startBalanceWithRetry(connection: signalR.HubConnection) {
    if (!this.isAdmin()) return;
    connection.start()
      .then(() => {
        if (this.isAdmin()) this.balanceHubConnected.set(true);
      })
      .catch(() => {
        this.balanceHubConnected.set(false);
        if (this.isAdmin()) {
          clearTimeout(this.balanceRetryTimer);
          this.balanceRetryTimer = setTimeout(() => this.startBalanceWithRetry(connection), 3000);
        }
      });
  }

  logout() {
    clearTimeout(this.balanceRetryTimer);
    this.balanceRetryTimer = undefined;
    this.balanceHubConnected.set(false);
    this.hub?.stop().catch(() => {});
    this.balanceHub?.stop().catch(() => {});
    this.hub = undefined;
    this.balanceHub = undefined;
    localStorage.removeItem(this.tokenKey);
    localStorage.removeItem(this.userKey);
    this.token.set(null);
    this.user.set(null);
    this.router.navigateByUrl('/login');
  }
}
