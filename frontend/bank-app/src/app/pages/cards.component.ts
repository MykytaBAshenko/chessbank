import { Component, DestroyRef, ElementRef, OnInit, ViewChild, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';
import { BankCardComponent, BankCardModel } from '../components/bank-card.component';

@Component({
  selector: 'app-cards',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, BankCardComponent],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Cards</h1>
        <p class="muted" style="margin:0">
          Manage virtual Visa &amp; Mastercard cards, freeze instantly, and move funds between balances and cards.
        </p>
      </div>
      <div class="row">
        <a routerLink="/balance"><button type="button">⇄ Wallets &amp; Ledger</button></a>
        <button type="button" class="btn-gold" (click)="openCreateModal()">+ New Card</button>
      </div>
    </div>

    <div class="alert ok" role="status" *ngIf="statusMsg()">{{ statusMsg() }}</div>
    <div class="alert error" role="alert" *ngIf="errorMsg()">{{ errorMsg() }}</div>

    <!-- Summary Strip -->
    <div class="grid-4" style="margin-bottom:1.25rem">
      <div class="card">
        <div class="muted" style="font-size:0.76rem;font-weight:700;text-transform:uppercase">USD Wallet</div>
        <div class="mono" style="font-size:1.45rem;font-weight:800;margin-top:0.2rem">
          \${{ walletAmount('USD') | number:'1.2-2' }}
        </div>
        <div class="muted" style="font-size:0.78rem">Available to load</div>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.76rem;font-weight:700;text-transform:uppercase">EUR Wallet</div>
        <div class="mono" style="font-size:1.45rem;font-weight:800;margin-top:0.2rem">
          €{{ walletAmount('EUR') | number:'1.2-2' }}
        </div>
        <div class="muted" style="font-size:0.78rem">Available to load</div>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.76rem;font-weight:700;text-transform:uppercase">Held on Cards</div>
        <div class="mono" style="font-size:1.35rem;font-weight:800;margin-top:0.2rem">
          \${{ totalOnCards('USD') | number:'1.2-2' }} · €{{ totalOnCards('EUR') | number:'1.2-2' }}
        </div>
        <div class="muted" style="font-size:0.78rem">Protected in card balances</div>
      </div>
      <div class="card">
        <div class="muted" style="font-size:0.76rem;font-weight:700;text-transform:uppercase">Active Cards</div>
        <div class="mono" style="font-size:1.45rem;font-weight:800;margin-top:0.2rem">
          {{ activeCardCount() }} / {{ cards().length }}
        </div>
        <div class="muted" style="font-size:0.78rem">Max 10 virtual cards</div>
      </div>
    </div>

    <!-- Empty State -->
    <section class="card" style="text-align:center;padding:2.5rem 1.5rem" *ngIf="cards().length === 0">
      <div style="font-size:2rem;margin-bottom:0.5rem">💳</div>
      <h2>No cards yet</h2>
      <p class="muted" style="max-width:460px;margin:0 auto 1.25rem">
        Issue a virtual Visa or Mastercard in USD or EUR with a real 16-digit card number, expiry date, and CVV.
      </p>
      <button type="button" class="btn-gold" (click)="openCreateModal()">+ Create Your First Card</button>
    </section>

    <!-- Main Revolut-style Workspace -->
    <div class="cards-workspace" *ngIf="selectedCard() as active" style="margin-bottom:1.25rem">
      <!-- Left: Card Spotlight, Controls & Selector -->
      <section class="card">
        <div class="between" style="margin-bottom:0.9rem">
          <div>
            <h2 style="margin:0">{{ active.label }}</h2>
            <span class="muted" style="font-size:0.84rem">
              {{ active.network }} · {{ active.currency }} ·
              <strong [style.color]="active.isFrozen ? 'var(--sapphire)' : 'var(--emerald)'">
                {{ active.isFrozen ? 'Frozen' : 'Active' }}
              </strong>
            </span>
          </div>
          <button
            type="button"
            class="sm"
            [attr.aria-pressed]="revealed()"
            (click)="revealed.set(!revealed())">
            {{ revealed() ? '🙈 Hide Details' : '👁 Show Details' }}
          </button>
        </div>

        <div class="hero-card-wrap">
          <app-bank-card [card]="active" [revealed]="revealed()" [interactive]="true" />
        </div>
        <p class="muted" style="text-align:center;font-size:0.78rem;margin:0.6rem 0 0">
          Tip: click the card number to show all 16 digits, or click <strong>CVV ↻</strong> to flip and tap the 3-digit CVV on the back.
        </p>

        <!-- Quick Revolut Action Buttons -->
        <div class="action-grid" style="margin-top:0.85rem">
          <button type="button" class="btn-emerald" (click)="setTransferDirection('ToCard')" [disabled]="active.isFrozen">
            ↓ Add Money
          </button>
          <button type="button" (click)="setTransferDirection('ToBalance')" [disabled]="active.isFrozen">
            ↑ Withdraw
          </button>
          <button type="button" (click)="setTransferDirection('CardToCard')" [disabled]="active.isFrozen">
            ⇄ Card → Card
          </button>
          <button type="button" (click)="toggleFreeze(active)">
            {{ active.isFrozen ? '☀ Unfreeze' : '❄ Freeze' }}
          </button>
          <button type="button" (click)="copyCardNumber(active)">
            📋 Copy Number
          </button>
          <button type="button" class="danger" (click)="openDeleteModal(active)">
            🗑 Delete Card
          </button>
        </div>

        <!-- Card Selector Strip -->
        <div style="margin-top:1.2rem;border-top:1px solid var(--border);padding-top:1rem">
          <div class="between" style="margin-bottom:0.65rem">
            <strong style="font-size:0.88rem">Your Cards ({{ cards().length }})</strong>
            <span class="muted" style="font-size:0.78rem">Select a card to manage</span>
          </div>
          <div class="selector-grid">
            <button
              type="button"
              class="card-thumb"
              *ngFor="let c of cards()"
              [class.selected]="c.id === active.id"
              (click)="selectCard(c)">
              <div class="between" style="width:100%">
                <span class="badge" [class.info]="c.network === 'Visa'" [class.warn]="c.network === 'Mastercard'">
                  {{ c.network }}
                </span>
                <span class="badge" [class.ok]="!c.isFrozen" [class.bad]="c.isFrozen">
                  {{ c.isFrozen ? 'Frozen' : 'Active' }}
                </span>
              </div>
              <div style="font-weight:700;font-size:0.9rem;text-align:left;width:100%;margin-top:0.35rem">{{ c.label }}</div>
              <div class="between" style="width:100%;margin-top:0.25rem">
                <span class="mono muted" style="font-size:0.78rem">•••• {{ c.cardNumber.slice(-4) }}</span>
                <strong class="mono" style="font-size:0.88rem">
                  {{ c.currency === 'USD' ? '$' : '€' }}{{ c.balance | number:'1.2-2' }}
                </strong>
              </div>
            </button>
          </div>
        </div>
      </section>

      <!-- Right: Balance <-> Card & Card -> Card Transfer Panel -->
      <section class="card">
        <h2 id="card-transfer-heading">Move Money ({{ active.currency }})</h2>
        <p class="muted" style="margin-top:0">
          Move funds between your {{ active.currency }} balance and <strong>{{ active.label }}</strong>
          (•••• {{ active.cardNumber.slice(-4) }}), or send directly to any {{ active.currency }} ChessBank card.
        </p>

        <div class="tabs" role="tablist" style="margin-bottom:1rem;width:100%">
          <button
            type="button"
            style="flex:1"
            [class.active]="transferDir() === 'ToCard'"
            (click)="setTransferDirection('ToCard')">
            Balance → Card
          </button>
          <button
            type="button"
            style="flex:1"
            [class.active]="transferDir() === 'ToBalance'"
            (click)="setTransferDirection('ToBalance')">
            Card → Balance
          </button>
          <button
            type="button"
            style="flex:1"
            [class.active]="transferDir() === 'CardToCard'"
            (click)="setTransferDirection('CardToCard')">
            Card → Card
          </button>
        </div>

        <div class="alert warn" *ngIf="active.isFrozen">
          This card is currently <strong>frozen</strong>. Unfreeze it before topping up, withdrawing, or sending to another card.
        </div>

        <div class="flow-summary">
          <div class="flow-box">
            <span class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">
              {{ transferDir() === 'ToCard' ? 'From ' + active.currency + ' Wallet' : 'From Card •••• ' + active.cardNumber.slice(-4) }}
            </span>
            <strong class="mono" style="font-size:1.15rem">
              {{ active.currency === 'USD' ? '$' : '€' }}{{ sourceAvailable() | number:'1.2-2' }}
            </strong>
          </div>
          <span class="flow-arrow" aria-hidden="true">→</span>
          <div class="flow-box">
            <span class="muted" style="font-size:0.74rem;text-transform:uppercase;font-weight:700">
              {{ destSummaryLabel(active) }}
            </span>
            <strong class="mono" style="font-size:1.15rem" *ngIf="transferDir() !== 'CardToCard'; else c2cDestLabel">
              {{ active.currency === 'USD' ? '$' : '€' }}{{ destAvailable() | number:'1.2-2' }}
            </strong>
            <ng-template #c2cDestLabel>
              <strong class="mono" style="font-size:1rem">
                {{ formattedTargetPreview() }}
              </strong>
            </ng-template>
          </div>
        </div>

        <form (ngSubmit)="submitCardTransfer()" aria-labelledby="card-transfer-heading" style="margin-top:1rem">
          <div *ngIf="transferDir() === 'CardToCard'" style="margin-bottom:0.85rem">
            <div *ngIf="otherCards().length > 0" style="margin-bottom:0.65rem">
              <div class="muted" style="font-size:0.78rem;margin-bottom:0.35rem">Quick-pick one of your cards (same or cross-currency):</div>
              <div class="row">
                <button
                  type="button"
                  class="chip"
                  *ngFor="let oc of otherCards()"
                  [class.selected]="cleanDigits(targetCardNumber) === oc.cardNumber"
                  (click)="targetCardNumber = formatCardInput(oc.cardNumber)">
                  {{ oc.label }} ({{ oc.currency }}) •••• {{ oc.cardNumber.slice(-4) }}
                </button>
              </div>
            </div>

            <div class="field" style="margin-bottom:0">
              <label for="ct-target-card">Destination Card Number (16 digits — USD or EUR)</label>
              <input
                id="ct-target-card"
                name="targetCardNumber"
                type="text"
                inputmode="numeric"
                autocomplete="off"
                autocorrect="off"
                spellcheck="false"
                maxlength="19"
                [(ngModel)]="targetCardNumber"
                placeholder="4532 1234 5678 9012"
                required>
            </div>
          </div>

          <div class="row" style="margin-bottom:0.85rem">
            <button type="button" class="chip" (click)="transferAmount = 25">{{ active.currency === 'USD' ? '$' : '€' }}25</button>
            <button type="button" class="chip" (click)="transferAmount = 100">{{ active.currency === 'USD' ? '$' : '€' }}100</button>
            <button type="button" class="chip" (click)="transferAmount = 500">{{ active.currency === 'USD' ? '$' : '€' }}500</button>
            <button type="button" class="chip" (click)="transferAmount = sourceAvailable()" [disabled]="sourceAvailable() <= 0">Max</button>
          </div>

          <div class="field">
            <label for="ct-amount">Amount ({{ active.currency }})</label>
            <input
              id="ct-amount"
              name="amount"
              type="number"
              inputmode="decimal"
              step="0.01"
              min="0.01"
              [(ngModel)]="transferAmount"
              required>
          </div>

          <div class="card-subtle" style="margin-bottom:0.9rem;font-size:0.83rem" *ngIf="transferDir() === 'CardToCard' && fxRate() as fx">
            <ng-container *ngIf="matchedOwnTargetCard() as targetCard; else externalFxNote">
              <ng-container *ngIf="targetCard.currency !== active.currency; else sameCurNote">
                <div>
                  Cross-currency FX (<strong>{{ active.currency }} → {{ targetCard.currency }}</strong>):
                  <strong class="mono">1 {{ active.currency }} = {{ effectiveRate(active.currency, targetCard.currency) | number:'1.4-4' }} {{ targetCard.currency }}</strong>
                </div>
                <div class="mono" style="margin-top:0.25rem">
                  Bank fee (0.50 + 1%): <strong>{{ previewFee(transferAmount) | number:'1.2-2' }} {{ active.currency }}</strong> ·
                  Total debit: <strong>{{ (transferAmount + previewFee(transferAmount)) | number:'1.2-2' }} {{ active.currency }}</strong> ·
                  Target gets: <strong style="color:var(--emerald)">{{ previewConverted(active.currency, targetCard.currency, transferAmount) | number:'1.2-2' }} {{ targetCard.currency }}</strong>
                </div>
              </ng-container>
              <ng-template #sameCurNote>
                Same currency (<strong>{{ active.currency }}</strong>) — zero transfer fee.
              </ng-template>
            </ng-container>
            <ng-template #externalFxNote>
              Same-currency transfers are free. If the destination card uses {{ active.currency === 'USD' ? 'EUR' : 'USD' }},
              it converts automatically at <strong class="mono">1 EUR = {{ fx.effectiveEurToUsd | number:'1.4-4' }} USD</strong>
              with a <strong>0.50 + 1%</strong> bank fee.
            </ng-template>
          </div>

          <div class="field">
            <label for="ct-note">Reference note (optional)</label>
            <input
              id="ct-note"
              name="description"
              [(ngModel)]="transferNote"
              maxlength="120"
              placeholder="e.g. Monthly travel budget">
          </div>

          <button
            type="submit"
            class="btn-gold"
            style="width:100%"
            [disabled]="active.isFrozen || submittingTransfer() || !(transferAmount > 0)">
            {{ transferButtonLabel(active) }}
          </button>
        </form>
      </section>
    </div>

    <!-- Card Activity Ledger -->
    <section class="card">
      <div class="between" style="margin-bottom:0.85rem">
        <h2 style="margin:0">Card Transfers Ledger</h2>
        <div class="row">
          <a routerLink="/balance" style="font-size:0.85rem">Full Wallet Ledger →</a>
          <button type="button" class="sm" (click)="load()">Refresh</button>
        </div>
      </div>

      <div class="table-wrapper" tabindex="0" role="region" aria-label="Card transfer history">
        <table>
          <thead>
            <tr>
              <th>Date</th>
              <th>Type</th>
              <th>Amount</th>
              <th>Status</th>
              <th>Description</th>
            </tr>
          </thead>
          <tbody>
            <tr *ngFor="let t of cardTransactions()">
              <td data-label="Date" class="mono muted">{{ t.createdAtUtc | date:'MMM d, HH:mm:ss' }}</td>
              <td data-label="Type">
                <span class="badge"
                  [class.info]="t.type === 'CardTopUp'"
                  [class.ok]="t.type === 'CardWithdraw' || (t.type === 'CardToCard' && t.toUserId === meId && t.fromUserId !== meId)"
                  [class.warn]="t.type === 'CardToCard' && t.fromUserId === meId">
                  {{ t.type === 'CardTopUp' ? 'Balance → Card' : (t.type === 'CardWithdraw' ? 'Card → Balance' : 'Card → Card') }}
                </span>
              </td>
              <td data-label="Amount" class="mono" style="font-weight:700"
                  [style.color]="t.type === 'CardWithdraw' || (t.type === 'CardToCard' && t.toUserId === meId && t.fromUserId !== meId) ? 'var(--emerald)' : 'var(--gold)'">
                {{ t.type === 'CardTopUp' ? '→ ' : (t.type === 'CardWithdraw' ? '← ' : '⇄ ') }}{{ t.amount | number:'1.2-2' }} {{ t.currency }}
              </td>
              <td data-label="Status"><span class="badge ok">{{ t.status }}</span></td>
              <td data-label="Description">{{ t.description }}</td>
            </tr>
            <tr *ngIf="cardTransactions().length === 0">
              <td colspan="5" class="muted">No card top-ups, withdrawals, or card-to-card transfers yet.</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- Create New Card Native Modal -->
    <dialog #createDialog aria-labelledby="create-card-title" closedby="any">
      <div class="between" style="margin-bottom:0.9rem">
        <h1 id="create-card-title" style="margin:0;font-size:1.3rem">Create Virtual Card</h1>
        <button type="button" class="sm" (click)="closeCreateModal()" aria-label="Close dialog">✕</button>
      </div>

      <div style="max-width:340px;margin:0 auto 1rem">
        <app-bank-card [card]="previewCard()" [revealed]="true" [compact]="true" [interactive]="false" />
      </div>

      <form (ngSubmit)="createCard()" aria-labelledby="create-card-title">
        <div class="field">
          <label for="card-label">Card Label</label>
          <input
            id="card-label"
            name="label"
            [(ngModel)]="newCard.label"
            maxlength="40"
            placeholder="e.g. Travel Visa, Subscriptions"
            autofocus
            required>
        </div>

        <fieldset class="choice-group">
          <legend>Card Network</legend>
          <div class="choice-row">
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="network" value="Visa" [(ngModel)]="newCard.network">
              <span class="choice-title">VISA</span>
              <span class="muted" style="font-size:0.78rem">Starts with 4</span>
            </label>
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="network" value="Mastercard" [(ngModel)]="newCard.network">
              <span class="choice-title">Mastercard</span>
              <span class="muted" style="font-size:0.78rem">Starts with 51–55</span>
            </label>
          </div>
        </fieldset>

        <fieldset class="choice-group">
          <legend>Currency</legend>
          <div class="choice-row">
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="currency" value="USD" [(ngModel)]="newCard.currency">
              <span class="choice-title">USD ($)</span>
              <span class="muted" style="font-size:0.78rem">Linked to USD wallet</span>
            </label>
            <label class="choice-card">
              <input type="radio" class="visually-hidden" name="currency" value="EUR" [(ngModel)]="newCard.currency">
              <span class="choice-title">EUR (€)</span>
              <span class="muted" style="font-size:0.78rem">Linked to EUR wallet</span>
            </label>
          </div>
        </fieldset>

        <fieldset class="choice-group">
          <legend>Card Style</legend>
          <div class="theme-row">
            <label class="theme-chip" *ngFor="let t of themes">
              <input type="radio" class="visually-hidden" name="designTheme" [value]="t.id" [(ngModel)]="newCard.designTheme">
              <span class="swatch" [style.background]="t.swatch"></span>
              <span>{{ t.name }}</span>
            </label>
          </div>
        </fieldset>

        <div class="row" style="justify-content:flex-end;margin-top:1.1rem">
          <button type="button" (click)="closeCreateModal()">Cancel</button>
          <button type="submit" class="btn-gold" [disabled]="creatingCard()">
            {{ creatingCard() ? 'Issuing...' : ('Create ' + newCard.network + ' Card') }}
          </button>
        </div>
      </form>
    </dialog>

    <!-- Delete Card Native Confirmation Modal -->
    <dialog #deleteDialog aria-labelledby="delete-card-title" closedby="any">
      <h1 id="delete-card-title" style="font-size:1.25rem;margin-bottom:0.5rem">Delete this card?</h1>
      <p *ngIf="pendingDeleteCard() as dc" style="margin-top:0">
        You are about to permanently delete <strong>{{ dc.label }}</strong> ({{ dc.network }} •••• {{ dc.cardNumber.slice(-4) }}).
      </p>
      <div class="alert warn" *ngIf="pendingDeleteCard() as dc">
        <ng-container *ngIf="dc.balance > 0; else emptyCardMsg">
          Its remaining balance of
          <strong>{{ dc.currency === 'USD' ? '$' : '€' }}{{ dc.balance | number:'1.2-2' }}</strong>
          will automatically be returned to your {{ dc.currency }} wallet.
        </ng-container>
        <ng-template #emptyCardMsg>
          This card has a zero balance and cannot be restored once deleted.
        </ng-template>
      </div>
      <div class="row" style="justify-content:flex-end;margin-top:1rem">
        <button type="button" autofocus (click)="closeDeleteModal()">Cancel</button>
        <button type="button" class="danger" (click)="confirmDeleteCard()">Delete Card</button>
      </div>
    </dialog>
  `,
  styles: [`
    .cards-workspace {
      display: grid;
      grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr);
      gap: 1.15rem;
      align-items: start;
    }

    @media (max-width: 980px) {
      .cards-workspace { grid-template-columns: 1fr; }
    }

    .hero-card-wrap {
      max-width: 430px;
      margin: 0 auto;
    }

    .action-grid {
      display: flex;
      flex-wrap: wrap;
      gap: 0.55rem;
      justify-content: center;
    }

    .selector-grid {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(190px, 1fr));
      gap: 0.65rem;
    }

    .card-thumb {
      flex-direction: column;
      align-items: flex-start;
      padding: 0.75rem 0.85rem;
      border-radius: 12px;
      background: var(--bg-elevated);
      border: 1px solid var(--border);
      min-height: 0;
    }

    .card-thumb.selected {
      border-color: var(--gold);
      background: var(--gold-soft);
      box-shadow: 0 0 0 1px var(--gold);
    }

    .flow-summary {
      display: grid;
      grid-template-columns: 1fr auto 1fr;
      gap: 0.65rem;
      align-items: center;
      background: var(--bg-elevated);
      border: 1px solid var(--border);
      border-radius: 12px;
      padding: 0.85rem;
    }

    .flow-box {
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
    }

    .flow-arrow {
      font-size: 1.25rem;
      color: var(--gold);
      font-weight: 800;
    }

    fieldset.choice-group {
      border: 0;
      padding: 0;
      margin: 0 0 0.9rem;
    }

    fieldset.choice-group legend {
      font-weight: 600;
      font-size: 0.85rem;
      color: var(--text-soft);
      margin-bottom: 0.45rem;
      padding: 0;
    }

    .choice-row {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 0.65rem;
    }

    .choice-card {
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
      padding: 0.7rem 0.85rem;
      border-radius: 12px;
      background: var(--bg-elevated);
      border: 2px solid var(--border);
      cursor: pointer;
    }

    .choice-card:has(> :checked) {
      border-color: var(--gold);
      background: var(--gold-soft);
    }

    .choice-card:has(> :focus-visible) {
      outline: 2px solid var(--gold);
      outline-offset: 2px;
    }

    .choice-title {
      font-weight: 800;
      font-size: 0.95rem;
      color: var(--text);
    }

    .theme-row {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
    }

    .theme-chip {
      display: inline-flex;
      align-items: center;
      gap: 0.45rem;
      padding: 0.4rem 0.75rem;
      border-radius: 999px;
      background: var(--bg-elevated);
      border: 2px solid var(--border);
      font-size: 0.82rem;
      font-weight: 600;
      cursor: pointer;
    }

    .theme-chip:has(> :checked) {
      border-color: var(--gold);
      background: var(--gold-soft);
    }

    .theme-chip:has(> :focus-visible) {
      outline: 2px solid var(--gold);
      outline-offset: 2px;
    }

    .swatch {
      width: 14px;
      height: 14px;
      border-radius: 50%;
      border: 1px solid rgba(255, 255, 255, 0.4);
    }
  `]
})
export class CardsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('createDialog') createDialog?: ElementRef<HTMLDialogElement>;
  @ViewChild('deleteDialog') deleteDialog?: ElementRef<HTMLDialogElement>;

  readonly meId = this.auth.user()?.id ?? '';
  readonly cards = signal<BankCardModel[]>([]);
  readonly balances = signal<any[]>([]);
  readonly fxRate = signal<any | null>(null);
  readonly transactions = signal<any[]>([]);
  readonly selectedCardId = signal<string | null>(null);
  readonly revealed = signal(false);
  readonly transferDir = signal<'ToCard' | 'ToBalance' | 'CardToCard'>('ToCard');
  readonly submittingTransfer = signal(false);
  readonly creatingCard = signal(false);
  readonly pendingDeleteCard = signal<BankCardModel | null>(null);
  readonly statusMsg = signal<string | null>(null);
  readonly errorMsg = signal<string | null>(null);

  transferAmount = 100;
  transferNote = '';
  targetCardNumber = '';

  readonly themes = [
    { id: 'obsidian', name: 'Obsidian', swatch: 'linear-gradient(135deg, #1e293b, #090d16)' },
    { id: 'emerald', name: 'Emerald', swatch: 'linear-gradient(135deg, #065f46, #064e3b)' },
    { id: 'sapphire', name: 'Sapphire', swatch: 'linear-gradient(135deg, #1d4ed8, #1e3a8a)' },
    { id: 'gold', name: 'Royal Gold', swatch: 'linear-gradient(135deg, #92400e, #451a03)' },
    { id: 'rose', name: 'Crimson', swatch: 'linear-gradient(135deg, #9f1239, #4c0519)' }
  ];

  newCard: {
    label: string;
    network: 'Visa' | 'Mastercard';
    currency: 'USD' | 'EUR';
    designTheme: string;
  } = {
    label: 'Virtual Visa Card',
    network: 'Visa',
    currency: 'USD',
    designTheme: 'obsidian'
  };

  readonly selectedCard = computed(() => {
    const list = this.cards();
    if (list.length === 0) return null;
    const id = this.selectedCardId();
    return list.find(c => c.id === id) ?? list[0];
  });

  readonly otherCards = computed(() => {
    const active = this.selectedCard();
    if (!active) return [];
    return this.cards().filter(c => c.id !== active.id);
  });

  readonly activeCardCount = computed(() => this.cards().filter(c => !c.isFrozen).length);

  readonly cardTransactions = computed(() =>
    this.transactions().filter(t =>
      t.type === 'CardTopUp' || t.type === 'CardWithdraw' || t.type === 'CardToCard')
  );

  ngOnInit() {
    const requestedId = this.route.snapshot.queryParamMap.get('cardId');
    if (requestedId) this.selectedCardId.set(requestedId);

    this.load();

    this.signalr.balanceUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const list = this.balances();
        if (list.some(b => b.currency === evt.currency)) {
          const nowIso = new Date().toISOString();
          this.balances.set(list.map(b =>
            b.currency === evt.currency ? { ...b, amount: evt.newBalance, updatedAtUtc: nowIso } : b
          ));
        } else {
          this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
        }
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
      });

    this.signalr.cardUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => {
        const current = this.cards();
        if (evt.action === 'Deleted') {
          const remaining = current.filter(c => c.id !== evt.cardId);
          this.cards.set(remaining);
          if (this.selectedCardId() === evt.cardId) {
            this.selectedCardId.set(remaining[0]?.id ?? null);
          }
        } else if (current.some(c => c.id === evt.cardId)) {
          const nowIso = new Date().toISOString();
          this.cards.set(current.map(c =>
            c.id === evt.cardId
              ? { ...c, balance: evt.newCardBalance, isFrozen: evt.isFrozen, updatedAtUtc: nowIso }
              : c
          ));
        } else {
          this.http.get<BankCardModel[]>('/api/balance/cards').subscribe(list => {
            this.cards.set(list);
            const cur = this.selectedCardId();
            if (!cur || !list.some(c => c.id === cur)) {
              this.selectedCardId.set(list[0]?.id ?? null);
            }
          });
        }
        this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
      });

    this.signalr.fxRateUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(fx => this.fxRate.set(fx));

    this.signalr.balanceReconnected$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  load() {
    this.http.get<BankCardModel[]>('/api/balance/cards').subscribe(list => {
      this.cards.set(list);
      const current = this.selectedCardId();
      if (!current || !list.some(c => c.id === current)) {
        this.selectedCardId.set(list[0]?.id ?? null);
      }
    });
    this.http.get<any[]>('/api/balance/me').subscribe(b => this.balances.set(b));
    this.http.get<any>('/api/balance/fx-rate').subscribe(fx => this.fxRate.set(fx));
    this.http.get<any[]>('/api/balance/transactions').subscribe(t => this.transactions.set(t));
  }

  matchedOwnTargetCard(): BankCardModel | null {
    const digits = this.cleanDigits(this.targetCardNumber);
    if (digits.length !== 16) return null;
    return this.cards().find(c => c.cardNumber === digits) ?? null;
  }

  effectiveRate(fromCur: string, toCur: string): number {
    if (fromCur === toCur) return 1;
    const fx = this.fxRate();
    if (!fx) return fromCur === 'EUR' ? 1.085 : 0.921659;
    return fromCur === 'EUR' ? Number(fx.effectiveEurToUsd) : Number(fx.effectiveUsdToEur);
  }

  previewFee(amount: number): number {
    const a = Number(amount || 0);
    if (a <= 0) return 0;
    return Math.round((0.5 + a * 0.01) * 100) / 100;
  }

  previewConverted(fromCur: string, toCur: string, amount: number): number {
    const a = Number(amount || 0);
    if (a <= 0) return 0;
    return Math.round(a * this.effectiveRate(fromCur, toCur) * 100) / 100;
  }

  walletAmount(currency: string): number {
    return Number(this.balances().find(b => b.currency === currency)?.amount ?? 0);
  }

  totalOnCards(currency: string): number {
    return this.cards()
      .filter(c => c.currency === currency)
      .reduce((acc, c) => acc + Number(c.balance ?? 0), 0);
  }

  sourceAvailable(): number {
    const c = this.selectedCard();
    if (!c) return 0;
    return this.transferDir() === 'ToCard' ? this.walletAmount(c.currency) : Number(c.balance ?? 0);
  }

  destAvailable(): number {
    const c = this.selectedCard();
    if (!c) return 0;
    return this.transferDir() === 'ToCard' ? Number(c.balance ?? 0) : this.walletAmount(c.currency);
  }

  destSummaryLabel(active: BankCardModel): string {
    const dir = this.transferDir();
    if (dir === 'ToCard') return `To Card •••• ${active.cardNumber.slice(-4)}`;
    if (dir === 'ToBalance') return `To ${active.currency} Wallet`;
    return 'To Destination Card';
  }

  cleanDigits(value: string): string {
    return (value ?? '').replace(/\D/g, '');
  }

  formatCardInput(digits: string): string {
    const d = this.cleanDigits(digits).slice(0, 16);
    return d.replace(/(.{4})/g, '$1 ').trim();
  }

  formattedTargetPreview(): string {
    const d = this.cleanDigits(this.targetCardNumber);
    if (d.length >= 4) return `•••• ${d.slice(-4)}`;
    return 'Enter 16 digits';
  }

  selectCard(c: BankCardModel) {
    this.selectedCardId.set(c.id ?? null);
    this.targetCardNumber = '';
    this.errorMsg.set(null);
  }

  setTransferDirection(dir: 'ToCard' | 'ToBalance' | 'CardToCard') {
    this.transferDir.set(dir);
    this.errorMsg.set(null);
  }

  transferButtonLabel(card: BankCardModel): string {
    const sym = card.currency === 'USD' ? '$' : '€';
    const amt = Number(this.transferAmount || 0).toFixed(2);
    if (this.submittingTransfer()) return 'Processing...';
    const dir = this.transferDir();
    if (dir === 'ToCard') return `Move ${sym}${amt} to Card`;
    if (dir === 'ToBalance') return `Withdraw ${sym}${amt} to Balance`;
    return `Send ${sym}${amt} to Card`;
  }

  previewCard(): BankCardModel {
    const u = this.auth.user();
    const holder = u ? `${u.firstName} ${u.lastName}`.trim() || u.username : 'CHESSBANK MEMBER';
    return {
      label: this.newCard.label || `${this.newCard.currency} ${this.newCard.network}`,
      network: this.newCard.network,
      currency: this.newCard.currency,
      cardNumber: this.newCard.network === 'Visa' ? '4532891044218890' : '5412758033196642',
      expiryMonth: new Date().getMonth() + 1,
      expiryYear: new Date().getFullYear() + 4,
      cvv: '842',
      cardholderName: holder,
      balance: 0,
      isFrozen: false,
      designTheme: this.newCard.designTheme
    };
  }

  openCreateModal() {
    this.errorMsg.set(null);
    this.newCard = {
      label: 'Virtual Card',
      network: 'Visa',
      currency: 'USD',
      designTheme: 'obsidian'
    };
    const dlg = this.createDialog?.nativeElement;
    if (dlg && !dlg.open) {
      this.wireClosedByFallback(dlg);
      dlg.showModal();
    }
  }

  closeCreateModal() {
    this.createDialog?.nativeElement.close();
  }

  createCard() {
    this.statusMsg.set(null);
    this.errorMsg.set(null);
    this.creatingCard.set(true);

    const u = this.auth.user();
    const holder = u ? `${u.firstName} ${u.lastName}`.trim() || u.username : '';

    this.http.post<BankCardModel>('/api/balance/cards', {
      network: this.newCard.network,
      currency: this.newCard.currency,
      label: this.newCard.label,
      cardholderName: holder,
      designTheme: this.newCard.designTheme
    }).subscribe({
      next: created => {
        this.creatingCard.set(false);
        this.closeCreateModal();
        this.selectedCardId.set(created.id ?? null);
        this.revealed.set(true);
        this.statusMsg.set(`Issued new ${created.network} card (•••• ${created.cardNumber.slice(-4)}).`);
        this.load();
      },
      error: err => {
        this.creatingCard.set(false);
        this.errorMsg.set(err.error?.error ?? 'Failed to create card.');
      }
    });
  }

  toggleFreeze(card: BankCardModel) {
    if (!card.id) return;
    this.statusMsg.set(null);
    this.errorMsg.set(null);
    const nextFrozen = !card.isFrozen;
    this.http.patch<BankCardModel>(`/api/balance/cards/${card.id}/freeze`, { isFrozen: nextFrozen }).subscribe({
      next: updated => {
        this.statusMsg.set(updated.isFrozen
          ? `${updated.label} frozen. Transfers and spending are paused.`
          : `${updated.label} unfrozen and ready to use.`);
        this.load();
      },
      error: err => this.errorMsg.set(err.error?.error ?? 'Failed to update card freeze status.')
    });
  }

  submitCardTransfer() {
    const card = this.selectedCard();
    if (!card?.id) return;
    this.statusMsg.set(null);
    this.errorMsg.set(null);

    if (this.transferDir() === 'CardToCard') {
      const targetDigits = this.cleanDigits(this.targetCardNumber);
      if (targetDigits.length !== 16) {
        this.errorMsg.set('Enter a valid 16-digit destination card number.');
        return;
      }
      this.submittingTransfer.set(true);
      this.http.post<any>(`/api/balance/cards/${card.id}/transfer-to-card`, {
        targetCardNumber: targetDigits,
        amount: Number(this.transferAmount),
        description: this.transferNote
      }).subscribe({
        next: res => {
          this.submittingTransfer.set(false);
          this.transferNote = '';
          this.targetCardNumber = '';
          this.statusMsg.set(res.transaction?.description ?? 'Card-to-card transfer completed.');
          this.load();
        },
        error: err => {
          this.submittingTransfer.set(false);
          this.errorMsg.set(err.error?.error ?? 'Card-to-card transfer failed.');
        }
      });
      return;
    }

    this.submittingTransfer.set(true);
    this.http.post<any>(`/api/balance/cards/${card.id}/transfer`, {
      direction: this.transferDir(),
      amount: Number(this.transferAmount),
      description: this.transferNote
    }).subscribe({
      next: res => {
        this.submittingTransfer.set(false);
        this.transferNote = '';
        this.statusMsg.set(res.transaction?.description ?? 'Card transfer completed.');
        this.load();
      },
      error: err => {
        this.submittingTransfer.set(false);
        this.errorMsg.set(err.error?.error ?? 'Card transfer failed.');
      }
    });
  }

  openDeleteModal(card: BankCardModel) {
    this.errorMsg.set(null);
    this.pendingDeleteCard.set(card);
    const dlg = this.deleteDialog?.nativeElement;
    if (dlg && !dlg.open) {
      this.wireClosedByFallback(dlg);
      dlg.showModal();
    }
  }

  closeDeleteModal() {
    this.deleteDialog?.nativeElement.close();
    this.pendingDeleteCard.set(null);
  }

  confirmDeleteCard() {
    const card = this.pendingDeleteCard();
    if (!card?.id) return;
    this.statusMsg.set(null);
    this.errorMsg.set(null);

    this.http.delete<any>(`/api/balance/cards/${card.id}`).subscribe({
      next: res => {
        this.closeDeleteModal();
        const refundNote = res.refundedAmount > 0
          ? ` Returned ${Number(res.refundedAmount).toFixed(2)} ${res.currency} to your ${res.currency} balance.`
          : '';
        this.statusMsg.set(`Deleted ${card.label} (•••• ${card.cardNumber.slice(-4)}).${refundNote}`);
        this.load();
      },
      error: err => {
        this.closeDeleteModal();
        this.errorMsg.set(err.error?.error ?? 'Failed to delete card.');
      }
    });
  }

  copyCardNumber(card: BankCardModel) {
    if (navigator.clipboard?.writeText) {
      navigator.clipboard.writeText(card.cardNumber).then(() => {
        this.statusMsg.set(`Copied ${card.network} card number (•••• ${card.cardNumber.slice(-4)}).`);
      }).catch(() => {
        this.statusMsg.set(`Card number: ${card.cardNumber}`);
      });
    } else {
      this.statusMsg.set(`Card number: ${card.cardNumber}`);
    }
  }

  private wireClosedByFallback(dlg: HTMLDialogElement) {
    if ('closedBy' in HTMLDialogElement.prototype || (dlg as any).__cbWired) return;
    (dlg as any).__cbWired = true;
    let pressedOutside = false;
    const isOutside = (e: PointerEvent) => {
      const r = dlg.getBoundingClientRect();
      return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
    };
    dlg.addEventListener('pointerdown', e => { pressedOutside = isOutside(e); });
    dlg.addEventListener('pointerup', e => { if (pressedOutside && isOutside(e)) dlg.close(); });
  }
}
