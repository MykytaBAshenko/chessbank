import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';

@Component({
  selector: 'app-chat',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Real-Time Messages</h1>
        <p class="muted" style="margin:0">Private friend chats, chess table threads, and direct Admin Support.</p>
      </div>
      <button type="button" class="btn-gold sm" (click)="openSupportChat()">🛡 Contact Admin Support</button>
    </div>

    <div class="chat-shell card" style="padding:0;overflow:hidden">
      <aside class="room-sidebar">
        <div style="padding:0.9rem 1rem;border-bottom:1px solid var(--border);font-weight:700;font-size:0.86rem" class="muted">
          CONVERSATIONS ({{ rooms().length }})
        </div>
        <div class="room-list">
          <div *ngFor="let r of rooms()" class="room-item" [class.selected]="selectedRoom()?.id === r.id" (click)="selectRoom(r)">
            <div class="avatar" style="width:34px;height:34px;font-size:0.75rem">
              {{ r.roomType === 'Support' ? '🛡' : r.roomType === 'Game' ? '♞' : '💬' }}
            </div>
            <div style="min-width:0;flex:1">
              <div style="font-weight:700;font-size:0.88rem;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">{{ r.name }}</div>
              <span class="badge" style="font-size:0.68rem;padding:0.1rem 0.45rem">{{ r.roomType }}</span>
            </div>
          </div>
          <p class="muted" style="padding:1rem;font-size:0.86rem" *ngIf="rooms().length === 0">
            No conversations yet. Start a chat from Friends or open Admin Support.
          </p>
        </div>
      </aside>

      <section class="chat-main">
        <ng-container *ngIf="selectedRoom() as room; else noRoom">
          <div class="chat-header between">
            <div>
              <strong>{{ room.name }}</strong>
              <span class="badge info" style="margin-left:0.5rem">{{ room.roomType }}</span>
            </div>
            <span class="muted" style="font-size:0.8rem">{{ messages().length }} messages</span>
          </div>

          <div class="messages" aria-live="polite">
            <div *ngFor="let m of messages()" class="msg-wrap" [class.mine]="m.senderUserId === meId">
              <div class="msg-bubble">
                <div class="msg-meta">
                  <strong>{{ m.senderUsername }}</strong>
                  <span>{{ m.sentAtUtc | date:'HH:mm' }}</span>
                </div>
                <div>{{ m.content }}</div>
              </div>
            </div>
            <p class="muted" style="text-align:center;margin:auto" *ngIf="messages().length === 0">
              No messages in this room yet. Say hello!
            </p>
          </div>

          <form (ngSubmit)="send()" class="chat-composer">
            <input name="draft" [(ngModel)]="draft" placeholder="Write a message..." required style="flex:1">
            <button type="submit" class="btn-gold">Send</button>
          </form>
        </ng-container>
        <ng-template #noRoom>
          <div style="margin:auto;text-align:center;padding:2rem" class="muted">
            Select a conversation on the left or open Admin Support.
          </div>
        </ng-template>
      </section>
    </div>
  `,
  styles: [`
    .chat-shell { display: grid; grid-template-columns: 300px 1fr; min-height: 540px; }
    .room-sidebar { border-right: 1px solid var(--border); background: var(--bg-elevated); display: flex; flex-direction: column; }
    .room-list { padding: 0.6rem; display: flex; flex-direction: column; gap: 0.35rem; overflow-y: auto; max-height: 500px; }
    .room-item {
      display: flex; align-items: center; gap: 0.65rem; padding: 0.65rem 0.75rem;
      border-radius: 10px; cursor: pointer; border: 1px solid transparent;
    }
    .room-item:hover { background: var(--surface); }
    .room-item.selected { background: var(--gold-soft); border-color: rgba(245, 158, 11, 0.35); }
    .chat-main { display: flex; flex-direction: column; min-height: 540px; }
    .chat-header { padding: 0.9rem 1.15rem; border-bottom: 1px solid var(--border); background: var(--surface-2); }
    .messages { flex: 1; overflow-y: auto; max-height: 410px; padding: 1rem 1.15rem; display: flex; flex-direction: column; gap: 0.65rem; }
    .msg-wrap { display: flex; justify-content: flex-start; }
    .msg-wrap.mine { justify-content: flex-end; }
    .msg-bubble {
      max-width: 75%; padding: 0.65rem 0.9rem; border-radius: 14px;
      background: var(--surface-2); border: 1px solid var(--border);
    }
    .msg-wrap.mine .msg-bubble {
      background: var(--gold-soft); border-color: rgba(245, 158, 11, 0.35);
    }
    .msg-meta { display: flex; justify-content: space-between; gap: 1rem; font-size: 0.74rem; color: var(--muted); margin-bottom: 0.2rem; }
    .chat-composer { display: flex; gap: 0.65rem; padding: 0.85rem 1.15rem; border-top: 1px solid var(--border); background: var(--bg-elevated); }
    @media (max-width: 760px) { .chat-shell { grid-template-columns: 1fr; } .room-sidebar { border-right: none; border-bottom: 1px solid var(--border); } }
  `]
})
export class ChatComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);

  readonly meId = this.auth.user()?.id ?? '';
  readonly rooms = signal<any[]>([]);
  readonly selectedRoom = signal<any | null>(null);
  readonly messages = signal<any[]>([]);
  draft = '';

  ngOnInit() {
    this.loadRooms();
    this.signalr.chatMessage$.subscribe(msg => {
      if (msg.roomId === this.selectedRoom()?.id && !this.messages().some(x => x.id === msg.id)) {
        this.messages.update(list => [...list, msg]);
      }
    });
  }

  loadRooms() {
    this.http.get<any[]>('/api/chat/rooms').subscribe(list => {
      this.rooms.set(list);
      if (!this.selectedRoom() && list.length > 0) {
        this.selectRoom(list[0]);
      }
    });
  }

  selectRoom(room: any) {
    this.selectedRoom.set(room);
    this.signalr.joinChatRoom(room.id);
    this.http.get<any[]>(`/api/chat/rooms/${room.id}/messages`).subscribe(m => this.messages.set(m));
  }

  openSupportChat() {
    this.http.post<any>('/api/chat/rooms/support', {}).subscribe(room => {
      this.loadRooms();
      this.selectRoom(room);
    });
  }

  send() {
    const room = this.selectedRoom();
    if (!room || !this.draft.trim()) return;
    const content = this.draft.trim();
    this.draft = '';
    this.http.post<any>(`/api/chat/rooms/${room.id}/messages`, { content }).subscribe(msg => {
      if (!this.messages().some(x => x.id === msg.id)) {
        this.messages.update(list => [...list, msg]);
      }
    });
  }
}
