import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';

@Component({
  selector: 'app-admin-chess',
  standalone: true,
  imports: [CommonModule],
  template: `
    <div class="between" style="margin-bottom:1rem">
      <h1 style="margin:0">Chess Games Monitor</h1>
      <button type="button" class="sm" (click)="load()">Refresh</button>
    </div>
    <section class="card">
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Chess games">
        <table>
          <thead><tr><th>Room</th><th>White</th><th>Black</th><th>Stake</th><th>Status</th><th>Reason</th><th>Created</th></tr></thead>
          <tbody>
            <tr *ngFor="let g of games()">
              <td data-label="Room">{{ g.roomName }}</td>
              <td data-label="White">{{ g.whiteUsername }}</td>
              <td data-label="Black">{{ g.blackUsername || '-' }}</td>
              <td data-label="Stake">{{ g.stakeAmount }} {{ g.currency }}</td>
              <td data-label="Status"><span class="badge">{{ g.status }}</span></td>
              <td data-label="Reason">{{ g.resultReason || '-' }}</td>
              <td data-label="Created">{{ g.createdAtUtc | date:'short' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  `
})
export class AdminChessComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly games = signal<any[]>([]);

  ngOnInit() { this.load(); }
  load() { this.http.get<any[]>('/api/admin/chess/games').subscribe(g => this.games.set(g)); }
}
