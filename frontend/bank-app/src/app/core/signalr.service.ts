import { Injectable, inject, signal } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { AuthService } from './auth.service';

@Injectable({ providedIn: 'root' })
export class SignalrService {
  private readonly auth = inject(AuthService);
  private connections: signalR.HubConnection[] = [];
  private chatHub?: signalR.HubConnection;
  private chessHub?: signalR.HubConnection;
  private balanceRetryTimer?: ReturnType<typeof setTimeout>;
  private started = false;

  readonly balanceHubConnected = signal(false);
  readonly balanceUpdated$ = new Subject<any>();
  readonly cardUpdated$ = new Subject<any>();
  readonly fxRateUpdated$ = new Subject<any>();
  readonly moneyRequestUpdated$ = new Subject<any>();
  readonly balanceReconnected$ = new Subject<void>();
  readonly notificationReceived$ = new Subject<any>();
  readonly presenceChanged$ = new Subject<{ userId: string; isOnline: boolean }>();
  readonly chatMessage$ = new Subject<any>();
  readonly chessUpdated$ = new Subject<any>();
  readonly onlineUserIds = signal<Set<string>>(new Set());

  async startAll(): Promise<void> {
    if (this.started || !this.auth.token()) return;
    this.started = true;

    const buildHub = (url: string) =>
      new signalR.HubConnectionBuilder()
        .withUrl(url, { accessTokenFactory: () => this.auth.token() ?? '' })
        .withAutomaticReconnect()
        .configureLogging(signalR.LogLevel.Warning)
        .build();

    const balanceHub = buildHub('/hubs/balance');
    balanceHub.on('BalanceUpdated', evt => this.balanceUpdated$.next(evt));
    balanceHub.on('CardUpdated', evt => this.cardUpdated$.next(evt));
    balanceHub.on('FxRateUpdated', fx => this.fxRateUpdated$.next(fx));
    balanceHub.on('MoneyRequestUpdated', evt => this.moneyRequestUpdated$.next(evt));
    balanceHub.onreconnecting(() => this.balanceHubConnected.set(false));
    balanceHub.onreconnected(() => {
      this.balanceHubConnected.set(true);
      this.balanceReconnected$.next();
    });
    balanceHub.onclose(() => this.balanceHubConnected.set(false));

    const notifHub = buildHub('/hubs/notifications');
    notifHub.on('NotificationReceived', evt => this.notificationReceived$.next(evt));

    const presenceHub = buildHub('/hubs/presence');
    presenceHub.on('PresenceChanged', (evt: { userId: string; isOnline: boolean }) => {
      const next = new Set(this.onlineUserIds());
      if (evt.isOnline) next.add(evt.userId);
      else next.delete(evt.userId);
      this.onlineUserIds.set(next);
      this.presenceChanged$.next(evt);
    });

    this.chatHub = buildHub('/hubs/chat');
    this.chatHub.on('ReceiveMessage', msg => this.chatMessage$.next(msg));

    this.chessHub = buildHub('/hubs/chess');
    this.chessHub.on('GameUpdated', g => this.chessUpdated$.next({ type: 'GameUpdated', game: g }));
    this.chessHub.on('MoveMade', data => this.chessUpdated$.next({ type: 'MoveMade', ...data }));
    this.chessHub.on('DrawOffered', data => this.chessUpdated$.next({ type: 'DrawOffered', ...data }));
    this.chessHub.on('GameEnded', g => this.chessUpdated$.next({ type: 'GameEnded', game: g }));
    this.chessHub.on('LobbyUpdated', data => this.chessUpdated$.next({ type: 'LobbyUpdated', ...data }));

    this.connections = [balanceHub, notifHub, presenceHub, this.chatHub, this.chessHub];
    this.startBalanceWithRetry(balanceHub);
    await Promise.allSettled([notifHub, presenceHub, this.chatHub, this.chessHub].map(c => c.start()));
  }

  private startBalanceWithRetry(hub: signalR.HubConnection) {
    if (!this.started || !this.auth.token()) return;
    hub.start()
      .then(() => {
        if (this.started) this.balanceHubConnected.set(true);
      })
      .catch(() => {
        this.balanceHubConnected.set(false);
        if (this.started && this.auth.token()) {
          clearTimeout(this.balanceRetryTimer);
          this.balanceRetryTimer = setTimeout(() => this.startBalanceWithRetry(hub), 3000);
        }
      });
  }

  async joinChatRoom(roomId: string) {
    if (this.chatHub?.state === signalR.HubConnectionState.Connected) {
      await this.chatHub.invoke('JoinRoom', roomId);
    }
  }

  async joinChessGame(gameId: string) {
    if (this.chessHub?.state === signalR.HubConnectionState.Connected) {
      await this.chessHub.invoke('JoinGame', gameId);
    }
  }

  async stopAll(): Promise<void> {
    this.started = false;
    clearTimeout(this.balanceRetryTimer);
    this.balanceRetryTimer = undefined;
    this.balanceHubConnected.set(false);
    await Promise.allSettled(this.connections.map(c => c.stop()));
    this.connections = [];
  }
}
