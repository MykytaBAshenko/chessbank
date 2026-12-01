import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';

@Component({
  selector: 'app-admin-chats',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <h1>Chat Oversight &amp; Support Desk</h1>
    <div class="chat-shell card" style="padding:0;overflow:hidden">
      <aside class="room-sidebar">
        <div style="padding:0.9rem 1rem;border-bottom:1px solid var(--border);font-weight:700;font-size:0.82rem" class="muted">
          ALL ROOMS ({{ rooms().length }})
        </div>
        <div class="room-list">
          <div *ngFor="let r of rooms()" (click)="openRoom(r)" class="room-item" [class.selected]="selected()?.id === r.id">
            <div style="font-weight:700;font-size:0.88rem">{{ r.name }}</div>
            <span class="badge">{{ r.roomType }}</span>
          </div>
        </div>
      </aside>
      <section class="chat-main" *ngIf="selected() as room; else pickRoom">
        <div class="chat-header between">
          <strong>{{ room.name }}</strong>
          <span class="badge">{{ room.roomType }}</span>
        </div>
        <div class="messages">
          <div *ngFor="let m of messages()" class="msg-row">
            <div class="between" style="font-size:0.78rem">
              <strong style="color:var(--accent)">{{ m.senderUsername }}</strong>
              <span class="muted mono">{{ m.sentAtUtc | date:'MMM d, HH:mm' }}</span>
            </div>
            <div style="margin-top:0.2rem">{{ m.content }}</div>
          </div>
          <p class="muted" *ngIf="messages().length === 0">No messages in this thread yet.</p>
        </div>
        <form (ngSubmit)="reply()" class="composer">
          <input name="draft" [(ngModel)]="draft" placeholder="Reply as Administrator..." required style="flex:1">
          <button type="submit" class="primary">Send Reply</button>
        </form>
      </section>
      <ng-template #pickRoom>
        <div style="margin:auto;padding:2rem" class="muted">Select a chat room to inspect or reply.</div>
      </ng-template>
    </div>
  `,
  styles: [`
    .chat-shell { display: grid; grid-template-columns: 290px 1fr; min-height: 520px; }
    .room-sidebar { border-right: 1px solid var(--border); background: var(--bg-elevated); }
    .room-list { padding: 0.6rem; display: flex; flex-direction: column; gap: 0.35rem; max-height: 480px; overflow-y: auto; }
    .room-item { padding: 0.65rem 0.75rem; border-radius: 10px; cursor: pointer; border: 1px solid transparent; display: flex; justify-content: space-between; align-items: center; }
    .room-item:hover { background: var(--surface); }
    .room-item.selected { background: var(--accent-soft); border-color: rgba(167, 139, 250, 0.35); }
    .chat-main { display: flex; flex-direction: column; min-height: 520px; }
    .chat-header { padding: 0.9rem 1.15rem; border-bottom: 1px solid var(--border); background: var(--surface-2); }
    .messages { flex: 1; overflow-y: auto; max-height: 390px; padding: 1rem 1.15rem; display: flex; flex-direction: column; gap: 0.6rem; }
    .msg-row { padding: 0.65rem 0.85rem; border-radius: 10px; background: var(--bg-elevated); border: 1px solid var(--border); }
    .composer { display: flex; gap: 0.65rem; padding: 0.85rem 1.15rem; border-top: 1px solid var(--border); background: var(--bg-elevated); }
    @media (max-width: 760px) { .chat-shell { grid-template-columns: 1fr; } }
  `]
})
export class AdminChatsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly rooms = signal<any[]>([]);
  readonly selected = signal<any | null>(null);
  readonly messages = signal<any[]>([]);
  draft = '';

  ngOnInit() {
    this.http.get<any[]>('/api/admin/chats').subscribe(r => {
      this.rooms.set(r);
      if (r.length > 0) this.openRoom(r[0]);
    });
  }

  openRoom(r: any) {
    this.selected.set(r);
    this.http.get<any[]>(`/api/admin/chats/${r.id}/messages`).subscribe(m => this.messages.set(m));
  }

  reply() {
    if (!this.selected() || !this.draft.trim()) return;
    const content = this.draft.trim();
    this.draft = '';
    this.http.post<any>(`/api/admin/chats/${this.selected().id}/messages`, { content }).subscribe(m => {
      this.messages.update(list => [...list, m]);
    });
  }
}
