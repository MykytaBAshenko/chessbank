import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';
import { ChessPieceComponent } from './chess-piece.component';

interface BoardSquare {
  coord: string;
  piece: string | null;
  isDark: boolean;
  fileLabel: string | null;
  rankLabel: string | null;
}

@Component({
  selector: 'app-chess',
  standalone: true,
  imports: [CommonModule, FormsModule, ChessPieceComponent],
  template: `
    <div class="between" style="margin-bottom:1.1rem">
      <div>
        <h1>Grandmaster Chess Arena</h1>
        <p class="muted" style="margin:0">Escrow-backed stakes, live clocks, legal move validation, and full match history.</p>
      </div>
      <div class="tabs" role="tablist" aria-label="Chess Arena sections">
        <button type="button" [class.active]="tab() === 'arena'" (click)="tab.set('arena')">Play Arena</button>
        <button type="button" [class.active]="tab() === 'create'" (click)="tab.set('create')">+ New Table</button>
        <button type="button" [class.active]="tab() === 'history'" (click)="tab.set('history')">
          Match History ({{ games().length }})
        </button>
      </div>
    </div>

    <div class="alert ok" role="status" *ngIf="msg()">{{ msg() }}</div>
    <div class="alert error" role="alert" *ngIf="err()">{{ err() }}</div>

    <!-- TAB 1: PLAY ARENA -->
    <ng-container *ngIf="tab() === 'arena'">
      <!-- Compact Open Tables Strip -->
      <section class="card" style="padding:0.9rem 1.15rem;margin-bottom:1.15rem" *ngIf="openOrActiveGames().length > 0">
        <div class="between" style="margin-bottom:0.55rem">
          <strong style="font-size:0.86rem;text-transform:uppercase;letter-spacing:0.06em" class="muted">
            Live &amp; Open Tables ({{ openOrActiveGames().length }})
          </strong>
          <button type="button" class="sm" (click)="loadGames()">Refresh</button>
        </div>
        <div class="tables-strip">
          <div class="table-pill" *ngFor="let g of openOrActiveGames()" [class.current]="activeGame()?.id === g.id">
            <div style="min-width:0">
              <div style="font-weight:700;font-size:0.88rem;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">{{ g.roomName }}</div>
              <div class="muted" style="font-size:0.76rem">
                {{ g.whiteUsername }} vs {{ g.blackUsername || 'Open' }} ·
                <span class="mono" style="color:var(--gold)">{{ g.stakeAmount > 0 ? (g.stakeAmount + ' ' + g.currency) : 'Free' }}</span>
              </div>
            </div>
            <div class="row">
              <span class="badge" [class.ok]="g.status === 'Active'" [class.warn]="g.status === 'Waiting' || g.status === 'Paused'">
                {{ g.status }}
              </span>
              <button type="button" class="sm btn-gold" *ngIf="g.status === 'Waiting' && g.whiteUserId !== meId" (click)="joinGame(g.id)">Join</button>
              <button type="button" class="sm" (click)="openGame(g.id)">Open</button>
            </div>
          </div>
        </div>
      </section>

      <!-- Main Board + Sidebar Panel -->
      <div class="arena-layout" *ngIf="activeGame() as g; else noActiveTable">
        <!-- Board Column -->
        <section class="card board-card">
          <!-- Opponent / Top Player Bar -->
          <div class="player-bar">
            <div class="row">
              <div class="avatar" style="width:34px;height:34px;font-size:0.8rem">
                {{ topPlayerName(g).slice(0, 2).toUpperCase() }}
              </div>
              <div>
                <div style="font-weight:700">{{ topPlayerName(g) }}</div>
                <div class="muted" style="font-size:0.76rem">{{ boardFlipped() ? 'White Pieces' : 'Black Pieces' }}</div>
              </div>
            </div>
            <div class="clock mono" [class.ticking]="isTopTurn(g) && g.status === 'Active'" [class.low]="topSeconds(g) < 30 && g.status === 'Active'">
              {{ formatClock(topSeconds(g)) }}
            </div>
          </div>

          <!-- 8x8 Board -->
          <div class="board" role="grid" aria-label="Chess board">
            <button type="button"
                    *ngFor="let sq of boardSquares(); trackBy: trackSquare"
                    class="square"
                    [class.dark]="sq.isDark"
                    [class.selected]="selectedSquare() === sq.coord"
                    [class.last-move]="lastMoveSquares().has(sq.coord)"
                    [class.legal-empty]="isLegalTarget(sq.coord) && !sq.piece"
                    [class.legal-capture]="isLegalTarget(sq.coord) && !!sq.piece"
                    (click)="onSquareClick(sq.coord)"
                    [attr.aria-label]="sq.coord + (sq.piece ? ' ' + sq.piece : '')">
              <app-chess-piece [piece]="sq.piece" />
              <span class="coord-rank" *ngIf="sq.rankLabel">{{ sq.rankLabel }}</span>
              <span class="coord-file" *ngIf="sq.fileLabel">{{ sq.fileLabel }}</span>
            </button>
          </div>

          <!-- Bottom Player Bar -->
          <div class="player-bar">
            <div class="row">
              <div class="avatar" style="width:34px;height:34px;font-size:0.8rem;background:linear-gradient(135deg,#10b981,#047857);color:#fff">
                {{ bottomPlayerName(g).slice(0, 2).toUpperCase() }}
              </div>
              <div>
                <div style="font-weight:700">{{ bottomPlayerName(g) }}</div>
                <div class="muted" style="font-size:0.76rem">{{ boardFlipped() ? 'Black Pieces' : 'White Pieces' }}</div>
              </div>
            </div>
            <div class="clock mono" [class.ticking]="!isTopTurn(g) && g.status === 'Active'" [class.low]="bottomSeconds(g) < 30 && g.status === 'Active'">
              {{ formatClock(bottomSeconds(g)) }}
            </div>
          </div>
        </section>

        <!-- Right Info, Controls, Notation & In-Game Chat -->
        <aside class="side-panel">
          <section class="card">
            <div class="between" style="margin-bottom:0.65rem">
              <div>
                <h2 style="margin:0">{{ g.roomName }}</h2>
                <div class="muted" style="font-size:0.82rem">
                  Pot: <strong class="mono" style="color:var(--gold)">{{ g.stakeAmount > 0 ? ((g.stakeAmount * 2) + ' ' + g.currency) : 'Friendly' }}</strong>
                  · {{ g.initialTimeSeconds / 60 | number:'1.0-0' }}+{{ g.incrementSeconds }}
                </div>
              </div>
              <button type="button" class="sm" (click)="boardFlipped.set(!boardFlipped())" title="Flip board">⇅ Flip</button>
            </div>

            <!-- Result Banner -->
            <div class="alert ok" *ngIf="g.status === 'Completed'" style="margin-bottom:0.75rem">
              <strong>Match Over · {{ g.resultReason }}</strong><br>
              <span *ngIf="g.isDraw">Draw — stakes refunded to both players.</span>
              <span *ngIf="!g.isDraw && g.winnerUserId">
                Winner: <strong>{{ g.winnerUserId === g.whiteUserId ? g.whiteUsername : g.blackUsername }}</strong>
                <span *ngIf="g.stakeAmount > 0"> (+{{ g.stakeAmount * 2 }} {{ g.currency }} pot)</span>
              </span>
            </div>

            <div class="alert warn" *ngIf="g.drawOfferByUserId && g.drawOfferByUserId !== meId" style="margin-bottom:0.75rem">
              Opponent offered a draw!
              <div class="row" style="margin-top:0.5rem">
                <button type="button" class="sm btn-emerald" (click)="acceptDraw()">Accept Draw</button>
                <button type="button" class="sm danger" (click)="declineDraw()">Decline</button>
              </div>
            </div>

            <!-- Action Controls -->
            <div class="row" style="margin-bottom:0.9rem">
              <button type="button" class="sm btn-gold" *ngIf="g.status === 'Waiting' && g.whiteUserId !== meId" (click)="joinGame(g.id)">Join &amp; Stake {{ g.stakeAmount }} {{ g.currency }}</button>
              <button type="button" class="sm" *ngIf="g.status === 'Active'" (click)="pauseGame()">⏸ Pause</button>
              <button type="button" class="sm btn-emerald" *ngIf="g.status === 'Paused'" (click)="resumeGame()">▶ Resume</button>
              <button type="button" class="sm" *ngIf="g.status === 'Active' && !g.drawOfferByUserId" (click)="offerDraw()">½ Offer Draw</button>
              <button type="button" class="sm danger" *ngIf="g.status === 'Active' || g.status === 'Paused' || (g.status === 'Waiting' && g.whiteUserId === meId)" (click)="resign()">
                {{ g.status === 'Waiting' ? '✕ Cancel Table' : '⚑ Resign' }}
              </button>
            </div>

            <!-- 2-Column Move Notation Sheet -->
            <div class="notation-box">
              <div class="between" style="padding:0.45rem 0.7rem;border-bottom:1px solid var(--border)">
                <strong style="font-size:0.78rem;text-transform:uppercase;letter-spacing:0.06em" class="muted">Move Sheet</strong>
                <span class="muted mono" style="font-size:0.75rem">{{ parsedMoves().length }} plies</span>
              </div>
              <div class="notation-grid" *ngIf="movePairs().length > 0; else noMoves">
                <div class="move-row" *ngFor="let pair of movePairs()">
                  <span class="move-num mono muted">{{ pair.num }}.</span>
                  <span class="move-cell mono" [class.latest]="pair.isWhiteLast">{{ pair.white }}</span>
                  <span class="move-cell mono" [class.latest]="pair.isBlackLast">{{ pair.black || '' }}</span>
                </div>
              </div>
              <ng-template #noMoves>
                <div class="muted" style="padding:0.9rem;font-size:0.84rem;text-align:center">
                  Waiting for White's opening move...
                </div>
              </ng-template>
            </div>
          </section>

          <!-- Integrated In-Game Chat -->
          <section class="card">
            <h3 style="margin-bottom:0.55rem;font-size:0.95rem">Table Chat</h3>
            <div class="chat-feed">
              <div *ngFor="let m of gameChatMessages()" class="chat-line">
                <strong style="color:var(--gold)">{{ m.senderUsername }}:</strong> {{ m.content }}
              </div>
              <div class="muted" style="font-size:0.82rem" *ngIf="gameChatMessages().length === 0">No messages yet. Say GLHF!</div>
            </div>
            <form (ngSubmit)="sendGameChat()" class="row" style="margin-top:0.6rem">
              <input name="chatDraft" [(ngModel)]="chatDraft" placeholder="Message table..." style="flex:1;min-height:38px" required>
              <button type="submit" class="sm btn-gold">Send</button>
            </form>
          </section>
        </aside>
      </div>

      <ng-template #noActiveTable>
        <section class="card" style="text-align:center;padding:3rem 1.5rem">
          <div style="font-size:2.8rem;margin-bottom:0.5rem">♞</div>
          <h2>Select an Open Table or Start a Match</h2>
          <p class="muted" style="max-width:44ch;margin:0 auto 1.25rem">
            Challenge friends for USD/EUR stakes or warm up on a free table. Stakes are held safely in escrow.
          </p>
          <button type="button" class="btn-gold" (click)="tab.set('create')">+ Create New Chess Table</button>
        </section>
      </ng-template>
    </ng-container>

    <!-- TAB 2: CREATE TABLE -->
    <section class="card" *ngIf="tab() === 'create'" style="max-width:680px">
      <h2>Configure New Chess Table</h2>
      <form (ngSubmit)="createGame()">
        <div class="field">
          <label for="cg-name">Table Title</label>
          <input id="cg-name" name="roomName" [(ngModel)]="createForm.roomName" placeholder="Grandmaster Blitz Arena">
        </div>

        <div class="field">
          <label>Time Control</label>
          <div class="row">
            <button type="button" class="chip" [class.selected]="createForm.initialTimeSeconds === 180 && createForm.incrementSeconds === 2"
                    (click)="setTime(180, 2)">3+2 Blitz</button>
            <button type="button" class="chip" [class.selected]="createForm.initialTimeSeconds === 300 && createForm.incrementSeconds === 0"
                    (click)="setTime(300, 0)">5+0 Blitz</button>
            <button type="button" class="chip" [class.selected]="createForm.initialTimeSeconds === 600 && createForm.incrementSeconds === 0"
                    (click)="setTime(600, 0)">10+0 Rapid</button>
            <button type="button" class="chip" [class.selected]="createForm.initialTimeSeconds === 900 && createForm.incrementSeconds === 10"
                    (click)="setTime(900, 10)">15+10 Classical</button>
          </div>
        </div>

        <div class="field">
          <label>Wager Stake (per player)</label>
          <div class="row" style="margin-bottom:0.5rem">
            <button type="button" class="chip" *ngFor="let amt of [0, 10, 25, 100, 500]"
                    [class.selected]="createForm.stakeAmount === amt" (click)="createForm.stakeAmount = amt">
              {{ amt === 0 ? 'Friendly (Free)' : amt }}
            </button>
          </div>
          <div class="grid-2">
            <div class="field" style="margin:0">
              <label for="cg-cur">Currency</label>
              <select id="cg-cur" name="currency" [(ngModel)]="createForm.currency">
                <option value="USD">USD ($)</option>
                <option value="EUR">EUR (€)</option>
              </select>
            </div>
            <div class="field" style="margin:0">
              <label for="cg-stake">Custom Stake</label>
              <input id="cg-stake" name="stake" type="number" min="0" step="5" [(ngModel)]="createForm.stakeAmount">
            </div>
          </div>
        </div>

        <div class="row" style="margin-top:1rem">
          <button type="submit" class="btn-gold">
            {{ createForm.stakeAmount > 0 ? ('Lock ' + createForm.stakeAmount + ' ' + createForm.currency + ' & Open Table') : 'Open Friendly Table' }}
          </button>
          <button type="button" (click)="tab.set('arena')">Cancel</button>
        </div>
      </form>
    </section>

    <!-- TAB 3: DEDICATED FULL-WIDTH MATCH HISTORY -->
    <section class="card" *ngIf="tab() === 'history'">
      <div class="between" style="margin-bottom:0.9rem">
        <div class="row">
          <h2 style="margin:0">Match History &amp; Rooms</h2>
          <div class="row">
            <button type="button" class="chip" *ngFor="let f of ['All', 'Open / Active', 'Completed']"
                    [class.selected]="historyFilter() === f" (click)="historyFilter.set(f)">{{ f }}</button>
          </div>
        </div>
        <button type="button" class="sm" (click)="loadGames()">Refresh</button>
      </div>

      <div class="table-wrapper" tabindex="0" role="region" aria-label="Chess match history">
        <table>
          <thead>
            <tr>
              <th>Table</th>
              <th>Matchup</th>
              <th>Stake</th>
              <th>Outcome / Status</th>
              <th>Moves</th>
              <th>Created</th>
              <th>Action</th>
            </tr>
          </thead>
          <tbody>
            <tr *ngFor="let g of filteredHistory()">
              <td data-label="Table"><strong>{{ g.roomName }}</strong></td>
              <td data-label="Matchup">
                <span>♔ {{ g.whiteUsername }}</span>
                <span class="muted"> vs </span>
                <span>♚ {{ g.blackUsername || 'Open Seat' }}</span>
              </td>
              <td data-label="Stake" class="mono">
                {{ g.stakeAmount > 0 ? (g.stakeAmount + ' ' + g.currency) : 'Free' }}
              </td>
              <td data-label="Outcome / Status">
                <span class="badge"
                      [class.ok]="g.status === 'Completed' && g.winnerUserId === meId"
                      [class.bad]="g.status === 'Completed' && g.winnerUserId && g.winnerUserId !== meId && (g.whiteUserId === meId || g.blackUserId === meId)"
                      [class.warn]="g.status === 'Waiting' || g.status === 'Paused'"
                      [class.info]="g.status === 'Active' || g.isDraw">
                  {{ outcomeLabel(g) }}
                </span>
              </td>
              <td data-label="Moves" class="mono">{{ moveCount(g) }}</td>
              <td data-label="Created" class="mono muted">{{ g.createdAtUtc | date:'MMM d, HH:mm' }}</td>
              <td data-label="Action">
                <div class="row">
                  <button type="button" class="sm btn-gold" *ngIf="g.status === 'Waiting' && g.whiteUserId !== meId" (click)="joinGame(g.id)">Join</button>
                  <button type="button" class="sm" (click)="openGameFromHistory(g.id)">
                    {{ g.status === 'Completed' ? 'Inspect' : 'Open' }}
                  </button>
                </div>
              </td>
            </tr>
            <tr *ngIf="filteredHistory().length === 0">
              <td colspan="7" class="muted">No chess games match this filter.</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: [`
    .tables-strip { display: grid; grid-template-columns: repeat(auto-fill, minmax(290px, 1fr)); gap: 0.65rem; }
    .table-pill {
      display: flex; justify-content: space-between; align-items: center; gap: 0.65rem;
      padding: 0.65rem 0.85rem; border-radius: 12px;
      background: var(--bg-elevated); border: 1px solid var(--border);
    }
    .table-pill.current { border-color: var(--gold); background: var(--gold-soft); }

    .arena-layout { display: grid; grid-template-columns: minmax(320px, 560px) 1fr; gap: 1.25rem; align-items: start; }
    @media (max-width: 1020px) { .arena-layout { grid-template-columns: 1fr; } }

    .board-card { display: flex; flex-direction: column; gap: 0.85rem; }
    .player-bar {
      display: flex; justify-content: space-between; align-items: center;
      padding: 0.55rem 0.75rem; border-radius: 12px; background: var(--bg-elevated); border: 1px solid var(--border);
    }
    .clock {
      padding: 0.35rem 0.75rem; border-radius: 8px; font-weight: 800; font-size: 1.05rem;
      background: var(--surface-2); border: 1px solid var(--border);
    }
    .clock.ticking { background: var(--gold); color: #090d16; border-color: transparent; }
    .clock.low { background: var(--danger); color: #fff; border-color: transparent; }

    .board {
      display: grid;
      grid-template-columns: repeat(8, 1fr);
      grid-template-rows: repeat(8, 1fr);
      width: 100%;
      aspect-ratio: 1;
      border: 3px solid var(--border-strong); border-radius: 10px; overflow: hidden;
      box-shadow: var(--shadow-md);
    }
    .square {
      position: relative; border: 0; border-radius: 0; min-height: 0; padding: 0;
      width: 100%; height: 100%; aspect-ratio: 1; overflow: hidden;
      display: grid; place-items: center;
      background: #ebd8b7; color: #111;
    }
    .square.dark { background: #9b6b43; }
    .square:hover { filter: brightness(1.06); }
    .square.last-move { box-shadow: inset 0 0 0 99px rgba(245, 158, 11, 0.28); }
    .square.selected { box-shadow: inset 0 0 0 4px #3b82f6; }
    .square.legal-empty::after {
      content: ""; width: 28%; height: 28%; border-radius: 50%;
      background: rgba(15, 23, 42, 0.32); position: absolute;
    }
    .square.legal-capture::after {
      content: ""; width: 82%; height: 82%; border-radius: 50%;
      border: 4px solid rgba(239, 68, 68, 0.72); position: absolute;
    }
    .coord-rank { position: absolute; top: 3px; left: 4px; font-size: 0.65rem; font-weight: 800; opacity: 0.65; pointer-events: none; }
    .coord-file { position: absolute; bottom: 2px; right: 4px; font-size: 0.65rem; font-weight: 800; opacity: 0.65; pointer-events: none; }

    .side-panel { display: flex; flex-direction: column; gap: 1rem; }
    .notation-box { border: 1px solid var(--border); border-radius: 12px; background: var(--bg-elevated); overflow: hidden; }
    .notation-grid { max-height: 210px; overflow-y: auto; padding: 0.4rem 0.65rem; display: flex; flex-direction: column; gap: 0.2rem; }
    .move-row { display: grid; grid-template-columns: 38px 1fr 1fr; gap: 0.4rem; align-items: center; font-size: 0.84rem; }
    .move-cell { padding: 0.18rem 0.45rem; border-radius: 6px; }
    .move-cell.latest { background: var(--gold-soft); color: var(--gold); font-weight: 700; }

    .chat-feed { max-height: 150px; overflow-y: auto; display: flex; flex-direction: column; gap: 0.35rem; padding: 0.5rem; background: var(--bg-elevated); border-radius: 10px; border: 1px solid var(--border); }
    .chat-line { font-size: 0.85rem; }
  `]
})
export class ChessComponent implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);

  readonly meId = this.auth.user()?.id ?? '';
  readonly tab = signal<'arena' | 'create' | 'history'>('arena');
  readonly historyFilter = signal<string>('All');
  readonly games = signal<any[]>([]);
  readonly activeGame = signal<any | null>(null);
  readonly legalMoves = signal<any[]>([]);
  readonly selectedSquare = signal<string | null>(null);
  readonly boardFlipped = signal(false);
  readonly whiteSeconds = signal(300);
  readonly blackSeconds = signal(300);
  readonly msg = signal<string | null>(null);
  readonly err = signal<string | null>(null);

  readonly gameChatRoomId = signal<string | null>(null);
  readonly gameChatMessages = signal<any[]>([]);
  chatDraft = '';

  createForm = { roomName: '', currency: 'USD', stakeAmount: 25, initialTimeSeconds: 300, incrementSeconds: 2 };
  private timerHandle?: any;

  // Computed board squares: ONLY recalculates when FEN or boardFlipped changes (zero flicker on timer tick!)
  readonly boardSquares = computed<BoardSquare[]>(() => {
    const fen = this.activeGame()?.fen ?? 'rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1';
    const flipped = this.boardFlipped();
    const rows = fen.split(' ')[0].split('/');
    const grid: (string | null)[][] = Array.from({ length: 8 }, () => Array(8).fill(null));

    for (let r = 0; r < 8; r++) {
      let c = 0;
      for (const ch of rows[r]) {
        if (/\d/.test(ch)) {
          c += Number(ch);
        } else {
          grid[r][c] = ch;
          c++;
        }
      }
    }

    const squares: BoardSquare[] = [];
    for (let vr = 0; vr < 8; vr++) {
      for (let vc = 0; vc < 8; vc++) {
        const r = flipped ? 7 - vr : vr;
        const c = flipped ? 7 - vc : vc;
        const coord = `${String.fromCharCode(97 + c)}${8 - r}`;
        squares.push({
          coord,
          piece: grid[r][c],
          isDark: (r + c) % 2 === 1,
          rankLabel: vc === 0 ? String(8 - r) : null,
          fileLabel: vr === 7 ? String.fromCharCode(97 + c) : null
        });
      }
    }
    return squares;
  });

  readonly parsedMoves = computed<string[]>(() => {
    const raw = this.activeGame()?.movesJson;
    if (!raw) return [];
    try { return JSON.parse(raw); } catch { return []; }
  });

  readonly lastMoveSquares = computed<Set<string>>(() => {
    const moves = this.parsedMoves();
    const set = new Set<string>();
    if (moves.length > 0) {
      const last = moves[moves.length - 1];
      if (last.length >= 4) {
        set.add(last.slice(0, 2));
        set.add(last.slice(2, 4));
      }
    }
    return set;
  });

  readonly movePairs = computed(() => {
    const m = this.parsedMoves();
    const pairs: { num: number; white: string; black?: string; isWhiteLast: boolean; isBlackLast: boolean }[] = [];
    for (let i = 0; i < m.length; i += 2) {
      pairs.push({
        num: i / 2 + 1,
        white: this.formatUci(m[i]),
        black: m[i + 1] ? this.formatUci(m[i + 1]) : undefined,
        isWhiteLast: i === m.length - 1,
        isBlackLast: i + 1 === m.length - 1
      });
    }
    return pairs;
  });

  readonly openOrActiveGames = computed(() =>
    this.games().filter(g => g.status === 'Waiting' || g.status === 'Active' || g.status === 'Paused')
  );

  readonly filteredHistory = computed(() => {
    const f = this.historyFilter();
    return this.games().filter(g => {
      if (f === 'Open / Active') return g.status === 'Waiting' || g.status === 'Active' || g.status === 'Paused';
      if (f === 'Completed') return g.status === 'Completed' || g.status === 'Cancelled';
      return true;
    });
  });

  ngOnInit() {
    this.loadGames(true);
    this.signalr.chessUpdated$.subscribe(evt => {
      if (evt.game && evt.game.id === this.activeGame()?.id) {
        this.openGame(evt.game.id, false);
      } else {
        this.loadGames();
      }
    });
    this.signalr.chatMessage$.subscribe(m => {
      if (m.roomId === this.gameChatRoomId() && !this.gameChatMessages().some(x => x.id === m.id)) {
        this.gameChatMessages.update(list => [...list, m]);
      }
    });
    this.timerHandle = setInterval(() => {
      const g = this.activeGame();
      if (!g || g.status !== 'Active') return;
      if (g.currentTurn === 'White') this.whiteSeconds.update(s => Math.max(0, s - 1));
      else this.blackSeconds.update(s => Math.max(0, s - 1));
    }, 1000);
  }

  ngOnDestroy() {
    if (this.timerHandle) clearInterval(this.timerHandle);
  }

  trackSquare(_index: number, sq: BoardSquare) { return sq.coord; }

  setTime(sec: number, inc: number) {
    this.createForm.initialTimeSeconds = sec;
    this.createForm.incrementSeconds = inc;
  }

  loadGames(autoOpenFirst = false) {
    this.http.get<any[]>('/api/chess/games').subscribe(list => {
      this.games.set(list);
      if (autoOpenFirst && !this.activeGame()) {
        const preferred = list.find(g => g.status === 'Active' || g.status === 'Waiting') ?? list[0];
        if (preferred) this.openGame(preferred.id);
      }
    });
  }

  createGame() {
    this.msg.set(null); this.err.set(null);
    this.http.post<any>('/api/chess/games', this.createForm).subscribe({
      next: g => {
        this.msg.set('Chess table opened!');
        this.tab.set('arena');
        this.loadGames();
        this.openGame(g.id);
      },
      error: e => this.err.set(e.error?.error ?? 'Could not create game')
    });
  }

  joinGame(id: string) {
    this.msg.set(null); this.err.set(null);
    this.http.post<any>(`/api/chess/games/${id}/join`, {}).subscribe({
      next: () => { this.tab.set('arena'); this.loadGames(); this.openGame(id); },
      error: e => this.err.set(e.error?.error ?? 'Could not join game')
    });
  }

  openGameFromHistory(id: string) {
    this.tab.set('arena');
    this.openGame(id);
  }

  openGame(id: string, autoFlip = true) {
    this.signalr.joinChessGame(id);
    this.http.get<any>(`/api/chess/games/${id}`).subscribe(res => {
      const g = res.game;
      this.activeGame.set(g);
      this.legalMoves.set(res.legalMoves ?? []);
      this.selectedSquare.set(null);
      if (autoFlip) {
        this.boardFlipped.set(g.blackUserId === this.meId);
      }

      // Compute accurate remaining clock including elapsed seconds since lastMoveAtUtc
      let wSec = g.whiteTimeRemainingSeconds;
      let bSec = g.blackTimeRemainingSeconds;
      if (g.status === 'Active' && g.lastMoveAtUtc) {
        const elapsed = Math.max(0, (Date.now() - Date.parse(g.lastMoveAtUtc)) / 1000);
        if (g.currentTurn === 'White') wSec = Math.max(0, wSec - elapsed);
        else bSec = Math.max(0, bSec - elapsed);
      }
      this.whiteSeconds.set(Math.round(wSec));
      this.blackSeconds.set(Math.round(bSec));

      this.initGameChat(id);
    });
  }

  initGameChat(gameId: string) {
    this.http.post<any>(`/api/chat/rooms/game/${gameId}`, {}).subscribe({
      next: room => {
        this.gameChatRoomId.set(room.id);
        this.signalr.joinChatRoom(room.id);
        this.http.get<any[]>(`/api/chat/rooms/${room.id}/messages`).subscribe(m => this.gameChatMessages.set(m));
      },
      error: () => {}
    });
  }

  sendGameChat() {
    const roomId = this.gameChatRoomId();
    if (!roomId || !this.chatDraft.trim()) return;
    const content = this.chatDraft.trim();
    this.chatDraft = '';
    this.http.post<any>(`/api/chat/rooms/${roomId}/messages`, { content }).subscribe(m => {
      if (!this.gameChatMessages().some(x => x.id === m.id)) {
        this.gameChatMessages.update(list => [...list, m]);
      }
    });
  }

  isLegalTarget(coord: string) {
    const sel = this.selectedSquare();
    return !!sel && this.legalMoves().some(m => m.from === sel && m.to === coord);
  }

  onSquareClick(coord: string) {
    const g = this.activeGame();
    if (!g || g.status !== 'Active') return;

    const sel = this.selectedSquare();
    if (sel && this.isLegalTarget(coord)) {
      this.err.set(null);
      this.http.post<any>(`/api/chess/games/${g.id}/move`, { from: sel, to: coord, promotion: 'q' }).subscribe({
        next: res => {
          this.activeGame.set(res.game);
          this.legalMoves.set(res.legalMoves ?? []);
          this.whiteSeconds.set(Math.round(res.game.whiteTimeRemainingSeconds));
          this.blackSeconds.set(Math.round(res.game.blackTimeRemainingSeconds));
          this.selectedSquare.set(null);
          if (res.game.status === 'Completed') this.loadGames();
        },
        error: e => this.err.set(e.error?.error ?? 'Illegal move')
      });
      return;
    }

    if (this.legalMoves().some(m => m.from === coord)) {
      this.selectedSquare.set(coord);
    } else {
      this.selectedSquare.set(null);
    }
  }

  topPlayerName(g: any) { return this.boardFlipped() ? g.whiteUsername : (g.blackUsername || 'Waiting for opponent...'); }
  bottomPlayerName(g: any) { return this.boardFlipped() ? (g.blackUsername || 'Waiting for opponent...') : g.whiteUsername; }
  isTopTurn(g: any) { return this.boardFlipped() ? g.currentTurn === 'White' : g.currentTurn === 'Black'; }
  topSeconds(_g: any) { return this.boardFlipped() ? this.whiteSeconds() : this.blackSeconds(); }
  bottomSeconds(_g: any) { return this.boardFlipped() ? this.blackSeconds() : this.whiteSeconds(); }

  formatUci(uci: string): string {
    return uci.length >= 4 ? `${uci.slice(0, 2)}→${uci.slice(2, 4)}${uci.slice(4)}` : uci;
  }

  moveCount(g: any): number {
    try { return (JSON.parse(g.movesJson || '[]') as string[]).length; } catch { return 0; }
  }

  outcomeLabel(g: any): string {
    if (g.status !== 'Completed') return g.status;
    if (g.isDraw) return `Draw (${g.resultReason})`;
    if (g.winnerUserId === this.meId) return `Won (${g.resultReason})`;
    if (g.whiteUserId === this.meId || g.blackUserId === this.meId) return `Lost (${g.resultReason})`;
    return g.resultReason || 'Completed';
  }

  formatClock(totalSec: number): string {
    const m = Math.floor(totalSec / 60);
    const s = Math.floor(totalSec % 60);
    return `${m}:${s < 10 ? '0' : ''}${s}`;
  }

  pauseGame() { this.http.post(`/api/chess/games/${this.activeGame().id}/pause`, {}).subscribe(() => this.openGame(this.activeGame().id, false)); }
  resumeGame() { this.http.post(`/api/chess/games/${this.activeGame().id}/resume`, {}).subscribe(() => this.openGame(this.activeGame().id, false)); }
  resign() { this.http.post(`/api/chess/games/${this.activeGame().id}/resign`, {}).subscribe(() => { this.loadGames(); this.openGame(this.activeGame().id, false); }); }
  offerDraw() { this.http.post(`/api/chess/games/${this.activeGame().id}/draw-offer`, {}).subscribe(() => this.openGame(this.activeGame().id, false)); }
  acceptDraw() { this.http.post(`/api/chess/games/${this.activeGame().id}/draw-accept`, {}).subscribe(() => { this.loadGames(); this.openGame(this.activeGame().id, false); }); }
  declineDraw() { this.http.post(`/api/chess/games/${this.activeGame().id}/draw-decline`, {}).subscribe(() => this.openGame(this.activeGame().id, false)); }
}
