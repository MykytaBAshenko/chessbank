import { Component, Input, signal } from '@angular/core';
import { CommonModule } from '@angular/common';

export interface BankCardModel {
  id?: string;
  label: string;
  network: 'Visa' | 'Mastercard' | string;
  currency: 'USD' | 'EUR' | string;
  cardNumber: string;
  expiryMonth: number;
  expiryYear: number;
  cvv: string;
  cardholderName: string;
  balance: number;
  isFrozen: boolean;
  designTheme: string;
  createdAtUtc?: string;
  updatedAtUtc?: string;
}

@Component({
  selector: 'app-bank-card',
  standalone: true,
  imports: [CommonModule],
  template: `
    <article
      class="bank-card-scene"
      [class.is-compact]="compact"
      [attr.aria-label]="cardData.label + ' ' + cardData.network + ' ending in ' + last4()">

      <div
        class="bank-card-inner"
        [class.is-flipped]="flipped()"
        [class.is-selected]="selected">

        <!-- FRONT FACE -->
        <div
          class="card-face front"
          [ngClass]="['theme-' + (cardData.designTheme || 'obsidian'), cardData.isFrozen ? 'is-frozen' : '']"
          [attr.inert]="flipped() ? '' : null">

          <div class="frozen-overlay" *ngIf="cardData.isFrozen">
            <span class="frozen-pill">❄ FROZEN</span>
          </div>

          <header class="card-top">
            <div class="brand-lockup">
              <span class="mini-crest" aria-hidden="true">♞</span>
              <div class="label-stack">
                <span class="card-label">{{ cardData.label || 'Virtual Card' }}</span>
                <span class="card-sub">ChessBank · {{ cardData.currency }}</span>
              </div>
            </div>
            <div class="top-right">
              <span class="cur-pill">{{ cardData.currency }}</span>
              <svg class="contactless" viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true">
                <path d="M8.5 14.5a3.5 3.5 0 0 0 0-5" />
                <path d="M12 17a7 7 0 0 0 0-10" />
                <path d="M15.5 19.5a10.5 10.5 0 0 0 0-15" />
              </svg>
            </div>
          </header>

          <div class="card-middle">
            <svg class="emv-chip" viewBox="0 0 46 34" width="42" height="31" aria-hidden="true">
              <defs>
                <linearGradient id="chipGold" x1="0" y1="0" x2="1" y2="1">
                  <stop offset="0%" stop-color="#fde68a" />
                  <stop offset="50%" stop-color="#f59e0b" />
                  <stop offset="100%" stop-color="#b45309" />
                </linearGradient>
              </defs>
              <rect x="0.5" y="0.5" width="45" height="33" rx="6" fill="url(#chipGold)" stroke="rgba(255,255,255,0.4)" />
              <path d="M15 1v32M31 1v32M1 12h14M31 12h14M1 22h14M31 22h14M15 17h16" stroke="rgba(69,26,3,0.45)" stroke-width="1.2" fill="none" />
            </svg>

            <div class="card-balance-wrap">
              <span class="bal-caption">Card Balance</span>
              <span class="card-balance mono">
                {{ cardData.currency === 'USD' ? '$' : '€' }}{{ cardData.balance | number:'1.2-2' }}
              </span>
            </div>
          </div>

          <div class="number-row">
            <button
              *ngIf="interactive; else staticNumber"
              type="button"
              class="number-toggle mono"
              [attr.aria-pressed]="numberShown()"
              [attr.title]="numberShown() ? 'Click to hide 16-digit card number' : 'Click to show 16-digit card number'"
              (click)="toggleNumber($event)">
              <span>{{ formattedNumber() }}</span>
              <span class="tap-hint">{{ numberShown() ? 'Hide' : '👁 Show' }}</span>
            </button>
            <ng-template #staticNumber>
              <div class="card-number mono">{{ formattedNumber() }}</div>
            </ng-template>
          </div>

          <footer class="card-bottom">
            <div class="holder-col">
              <span class="meta-label">Cardholder</span>
              <span class="meta-val holder-name">{{ (cardData.cardholderName || 'CHESSBANK MEMBER') | uppercase }}</span>
            </div>

            <div class="meta-col">
              <span class="meta-label">Exp</span>
              <span class="meta-val mono">{{ formattedExpiry() }}</span>
            </div>

            <div class="bottom-right">
              <button
                *ngIf="interactive"
                type="button"
                class="flip-btn"
                title="Flip card to view 3-digit CVV on the back"
                (click)="flip($event)">
                CVV ↻
              </button>

              <div class="network-mark" [attr.aria-label]="cardData.network">
                <span *ngIf="isVisa()" class="visa-mark">VISA</span>
                <svg *ngIf="!isVisa()" class="mc-mark" viewBox="0 0 44 28" width="42" height="26" aria-hidden="true">
                  <circle cx="15" cy="14" r="11" fill="#eb001b" fill-opacity="0.92" />
                  <circle cx="29" cy="14" r="11" fill="#f79e1b" fill-opacity="0.9" />
                  <path d="M22 5.4a11 11 0 0 0 0 17.2 11 11 0 0 0 0-17.2z" fill="#ff5f00" />
                </svg>
              </div>
            </div>
          </footer>
        </div>

        <!-- BACK FACE -->
        <div
          class="card-face back"
          [ngClass]="['theme-' + (cardData.designTheme || 'obsidian'), cardData.isFrozen ? 'is-frozen' : '']"
          [attr.inert]="!flipped() ? '' : null">

          <div class="mag-stripe" aria-hidden="true"></div>

          <div class="back-strip-row">
            <div class="sig-strip">
              <span class="sig-label">AUTHORIZED SIGNATURE</span>
              <span class="sig-name">{{ (cardData.cardholderName || 'CHESSBANK MEMBER') }}</span>
            </div>

            <button
              type="button"
              class="cvv-toggle mono"
              [attr.aria-pressed]="cvvShown()"
              [attr.title]="cvvShown() ? 'Click to hide 3-digit CVV' : 'Click to reveal 3-digit CVV'"
              (click)="toggleCvv($event)">
              <span class="cvv-cap">CVV</span>
              <span class="cvv-digits">{{ cvvShown() ? cardData.cvv : '•••' }}</span>
              <span class="cvv-hint">{{ cvvShown() ? 'Hide' : '👁 Tap' }}</span>
            </button>
          </div>

          <div class="back-info">
            <span>{{ cardData.label }} · •••• {{ last4() }}</span>
            <span class="mono">{{ cardData.currency === 'USD' ? '$' : '€' }}{{ cardData.balance | number:'1.2-2' }}</span>
          </div>

          <footer class="card-bottom">
            <span class="back-legal">Virtual debit card issued by ChessBank. Click CVV box to reveal 3-digit security code.</span>
            <div class="bottom-right">
              <button
                *ngIf="interactive"
                type="button"
                class="flip-btn"
                (click)="flip($event)">
                ↺ Front
              </button>
              <div class="network-mark" [attr.aria-label]="cardData.network">
                <span *ngIf="isVisa()" class="visa-mark">VISA</span>
                <svg *ngIf="!isVisa()" class="mc-mark" viewBox="0 0 44 28" width="42" height="26" aria-hidden="true">
                  <circle cx="15" cy="14" r="11" fill="#eb001b" fill-opacity="0.92" />
                  <circle cx="29" cy="14" r="11" fill="#f79e1b" fill-opacity="0.9" />
                  <path d="M22 5.4a11 11 0 0 0 0 17.2 11 11 0 0 0 0-17.2z" fill="#ff5f00" />
                </svg>
              </div>
            </div>
          </footer>
        </div>

      </div>
    </article>
  `,
  styles: [`
    :host {
      display: block;
      container-type: inline-size;
    }

    .bank-card-scene {
      perspective: 1100px;
    }

    .bank-card-inner {
      position: relative;
      aspect-ratio: 1.586 / 1;
      min-height: 196px;
      border-radius: 18px;
      transform-style: preserve-3d;
      transition: transform 0.55s cubic-bezier(0.22, 1, 0.36, 1), box-shadow 0.16s ease;
    }

    .bank-card-scene.is-compact .bank-card-inner {
      min-height: 176px;
      border-radius: 15px;
    }

    .bank-card-inner.is-flipped {
      transform: rotateY(180deg);
    }

    .bank-card-inner.is-selected {
      box-shadow: 0 0 0 3px var(--gold), 0 18px 36px rgba(2, 6, 23, 0.52);
    }

    @media (prefers-reduced-motion: reduce) {
      .bank-card-inner { transition: none; }
    }

    .card-face {
      position: absolute;
      inset: 0;
      backface-visibility: hidden;
      overflow: hidden;
      border-radius: 18px;
      padding: clamp(0.85rem, 4.6cqi, 1.3rem);
      color: #f8fafc;
      border: 1px solid rgba(255, 255, 255, 0.2);
      box-shadow: 0 16px 36px rgba(2, 6, 23, 0.45), inset 0 1px 0 rgba(255, 255, 255, 0.18);
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      gap: 0.4rem;
      user-select: none;
    }

    .bank-card-scene.is-compact .card-face {
      border-radius: 15px;
    }

    .card-face.back {
      transform: rotateY(180deg);
      padding-top: clamp(0.75rem, 4cqi, 1.1rem);
    }

    .card-face::before {
      content: "";
      position: absolute;
      inset: -45% -25% auto auto;
      width: 240px;
      height: 240px;
      border-radius: 50%;
      background: radial-gradient(circle, rgba(255, 255, 255, 0.2), transparent 68%);
      pointer-events: none;
    }

    .card-face::after {
      content: "";
      position: absolute;
      inset: auto auto -55% -25%;
      width: 210px;
      height: 210px;
      border-radius: 50%;
      background: radial-gradient(circle, rgba(255, 255, 255, 0.1), transparent 70%);
      pointer-events: none;
    }

    .card-face.theme-obsidian {
      background: linear-gradient(135deg, #1e293b 0%, #090d16 55%, #1e1b4b 100%);
    }
    .card-face.theme-emerald {
      background: linear-gradient(135deg, #065f46 0%, #064e3b 48%, #0f172a 100%);
    }
    .card-face.theme-sapphire {
      background: linear-gradient(135deg, #1d4ed8 0%, #1e3a8a 50%, #312e81 100%);
    }
    .card-face.theme-gold {
      background: linear-gradient(135deg, #92400e 0%, #451a03 52%, #b45309 100%);
    }
    .card-face.theme-rose {
      background: linear-gradient(135deg, #9f1239 0%, #4c0519 52%, #701a75 100%);
    }

    .card-face.is-frozen {
      filter: saturate(0.35) brightness(0.92);
    }

    .frozen-overlay {
      position: absolute;
      inset: 0;
      z-index: 4;
      background: linear-gradient(135deg, rgba(186, 230, 253, 0.18), rgba(15, 23, 42, 0.38));
      backdrop-filter: blur(1px);
      display: grid;
      place-items: start center;
      padding-top: 0.55rem;
      pointer-events: none;
    }

    .frozen-pill {
      padding: 0.24rem 0.72rem;
      border-radius: 999px;
      font-size: 0.7rem;
      font-weight: 800;
      letter-spacing: 0.14em;
      background: rgba(15, 23, 42, 0.88);
      color: #bae6fd;
      border: 1px solid rgba(186, 230, 253, 0.55);
      box-shadow: 0 6px 18px rgba(0, 0, 0, 0.4);
    }

    .card-top, .card-middle, .card-bottom {
      position: relative;
      z-index: 5;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 0.45rem;
    }

    .brand-lockup {
      display: flex;
      align-items: center;
      gap: 0.55rem;
      min-width: 0;
    }

    .mini-crest {
      width: 28px;
      height: 28px;
      border-radius: 8px;
      background: rgba(255, 255, 255, 0.16);
      border: 1px solid rgba(255, 255, 255, 0.25);
      display: grid;
      place-items: center;
      font-size: 0.95rem;
      flex-shrink: 0;
    }

    .label-stack {
      display: flex;
      flex-direction: column;
      min-width: 0;
    }

    .card-label {
      font-weight: 700;
      font-size: clamp(0.78rem, 3.5cqi, 0.94rem);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .card-sub {
      font-size: 0.66rem;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      color: rgba(248, 250, 252, 0.72);
    }

    .top-right, .bottom-right {
      display: flex;
      align-items: center;
      gap: 0.45rem;
      flex-shrink: 0;
    }

    .cur-pill {
      padding: 0.15rem 0.5rem;
      border-radius: 999px;
      font-size: 0.68rem;
      font-weight: 800;
      letter-spacing: 0.06em;
      background: rgba(255, 255, 255, 0.16);
      border: 1px solid rgba(255, 255, 255, 0.24);
    }

    .contactless { opacity: 0.78; }

    .card-balance-wrap {
      display: flex;
      flex-direction: column;
      align-items: flex-end;
    }

    .bal-caption {
      font-size: 0.62rem;
      text-transform: uppercase;
      letter-spacing: 0.09em;
      color: rgba(248, 250, 252, 0.72);
    }

    .card-balance {
      font-size: clamp(1rem, 5.2cqi, 1.4rem);
      font-weight: 800;
      letter-spacing: -0.02em;
    }

    .number-row {
      position: relative;
      z-index: 5;
    }

    .card-number {
      font-size: clamp(0.9rem, 4.9cqi, 1.24rem);
      font-weight: 600;
      letter-spacing: 0.11em;
      text-shadow: 0 1px 2px rgba(0, 0, 0, 0.45);
      white-space: nowrap;
    }

    .number-toggle {
      width: 100%;
      min-height: 36px;
      padding: 0.28rem 0.55rem;
      margin: 0 -0.25rem;
      border-radius: 10px;
      border: 1px dashed rgba(255, 255, 255, 0.22);
      background: rgba(2, 6, 23, 0.22);
      color: #ffffff;
      justify-content: space-between;
      font-size: clamp(0.84rem, 4.5cqi, 1.16rem);
      font-weight: 700;
      letter-spacing: 0.09em;
      text-shadow: 0 1px 2px rgba(0, 0, 0, 0.45);
      white-space: nowrap;
    }

    .number-toggle:hover:not(:disabled) {
      background: rgba(255, 255, 255, 0.14);
      border-color: rgba(255, 255, 255, 0.5);
    }

    .tap-hint {
      font-family: 'Inter', system-ui, sans-serif;
      font-size: 0.68rem;
      letter-spacing: 0.02em;
      font-weight: 700;
      padding: 0.12rem 0.42rem;
      border-radius: 999px;
      background: rgba(255, 255, 255, 0.16);
      color: #f8fafc;
    }

    .flip-btn {
      min-height: 28px;
      padding: 0.18rem 0.52rem;
      border-radius: 999px;
      font-size: 0.7rem;
      font-weight: 700;
      background: rgba(255, 255, 255, 0.16);
      border: 1px solid rgba(255, 255, 255, 0.28);
      color: #ffffff;
    }

    .flip-btn:hover:not(:disabled) {
      background: rgba(255, 255, 255, 0.28);
      border-color: rgba(255, 255, 255, 0.55);
    }

    .holder-col {
      min-width: 0;
      display: flex;
      flex-direction: column;
    }

    .meta-col {
      display: flex;
      flex-direction: column;
      flex-shrink: 0;
    }

    .meta-label {
      font-size: 0.58rem;
      text-transform: uppercase;
      letter-spacing: 0.1em;
      color: rgba(248, 250, 252, 0.66);
    }

    .meta-val {
      font-size: clamp(0.7rem, 3.1cqi, 0.84rem);
      font-weight: 700;
    }

    .holder-name {
      max-width: 135px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .network-mark {
      display: flex;
      align-items: center;
      justify-content: flex-end;
      flex-shrink: 0;
    }

    .visa-mark {
      font-style: italic;
      font-weight: 900;
      font-size: clamp(1rem, 5cqi, 1.38rem);
      letter-spacing: 0.04em;
      color: #ffffff;
      text-shadow: 0 2px 6px rgba(0, 0, 0, 0.35);
    }

    /* Back of Card */
    .mag-stripe {
      position: relative;
      z-index: 5;
      margin: 0 calc(-1 * clamp(0.85rem, 4.6cqi, 1.3rem));
      height: clamp(28px, 14cqi, 40px);
      background: linear-gradient(180deg, #020617 0%, #1e293b 55%, #020617 100%);
      border-top: 1px solid rgba(255, 255, 255, 0.12);
      border-bottom: 1px solid rgba(255, 255, 255, 0.12);
    }

    .back-strip-row {
      position: relative;
      z-index: 5;
      display: grid;
      grid-template-columns: 1fr auto;
      gap: 0.55rem;
      align-items: stretch;
    }

    .sig-strip {
      background: repeating-linear-gradient(
        -45deg,
        rgba(241, 245, 249, 0.92),
        rgba(241, 245, 249, 0.92) 6px,
        rgba(226, 232, 240, 0.92) 6px,
        rgba(226, 232, 240, 0.92) 12px
      );
      color: #0f172a;
      border-radius: 8px;
      padding: 0.3rem 0.6rem;
      display: flex;
      flex-direction: column;
      justify-content: center;
      min-width: 0;
    }

    .sig-label {
      font-size: 0.52rem;
      font-weight: 800;
      letter-spacing: 0.08em;
      color: #475569;
    }

    .sig-name {
      font-style: italic;
      font-weight: 700;
      font-size: 0.82rem;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .cvv-toggle {
      min-height: 42px;
      padding: 0.3rem 0.65rem;
      border-radius: 8px;
      border: 2px solid rgba(245, 158, 11, 0.7);
      background: #f8fafc;
      color: #0f172a;
      display: flex;
      align-items: center;
      gap: 0.4rem;
      flex-shrink: 0;
    }

    .cvv-toggle:hover:not(:disabled) {
      background: #fef3c7;
      border-color: #f59e0b;
    }

    .cvv-cap {
      font-family: 'Inter', system-ui, sans-serif;
      font-size: 0.58rem;
      font-weight: 800;
      color: #475569;
      text-transform: uppercase;
    }

    .cvv-digits {
      font-size: 0.98rem;
      font-weight: 800;
      letter-spacing: 0.12em;
      min-width: 3ch;
      text-align: center;
    }

    .cvv-hint {
      font-family: 'Inter', system-ui, sans-serif;
      font-size: 0.64rem;
      font-weight: 700;
      color: #b45309;
    }

    .back-info {
      position: relative;
      z-index: 5;
      display: flex;
      justify-content: space-between;
      align-items: center;
      font-size: 0.76rem;
      color: rgba(248, 250, 252, 0.85);
      font-weight: 600;
    }

    .back-legal {
      font-size: 0.64rem;
      line-height: 1.25;
      color: rgba(248, 250, 252, 0.68);
      max-width: 62%;
    }

    @container (width < 290px) {
      .emv-chip { width: 32px; height: 24px; }
      .card-sub, .tap-hint, .back-legal { display: none; }
      .holder-name { max-width: 85px; }
    }
  `]
})
export class BankCardComponent {
  private _card!: BankCardModel;
  private _globalRevealed = false;

  readonly flipped = signal(false);
  readonly localNumberToggle = signal<boolean | null>(null);
  readonly localCvvToggle = signal<boolean | null>(null);

  @Input({ required: true })
  set card(value: BankCardModel) {
    if (this._card?.id !== value?.id) {
      this.flipped.set(false);
      this.localNumberToggle.set(null);
      this.localCvvToggle.set(null);
    }
    this._card = value;
  }
  get cardData(): BankCardModel {
    return this._card;
  }

  @Input()
  set revealed(value: boolean) {
    this._globalRevealed = value;
    this.localNumberToggle.set(null);
    this.localCvvToggle.set(null);
  }

  @Input() compact = false;
  @Input() selected = false;
  @Input() interactive = true;

  numberShown(): boolean {
    return this.localNumberToggle() ?? this._globalRevealed;
  }

  cvvShown(): boolean {
    return this.localCvvToggle() ?? this._globalRevealed;
  }

  toggleNumber(event: Event) {
    event.preventDefault();
    event.stopPropagation();
    this.localNumberToggle.set(!this.numberShown());
  }

  toggleCvv(event: Event) {
    event.preventDefault();
    event.stopPropagation();
    this.localCvvToggle.set(!this.cvvShown());
  }

  flip(event: Event) {
    event.preventDefault();
    event.stopPropagation();
    this.flipped.update(v => !v);
  }

  isVisa(): boolean {
    return String(this._card?.network).toLowerCase() === 'visa';
  }

  last4(): string {
    const digits = (this._card?.cardNumber ?? '').replace(/\D/g, '');
    return digits.length >= 4 ? digits.slice(-4) : '0000';
  }

  formattedNumber(): string {
    const digits = (this._card?.cardNumber ?? '').replace(/\D/g, '').padEnd(16, '0').slice(0, 16);
    if (this.numberShown()) {
      return `${digits.slice(0, 4)} ${digits.slice(4, 8)} ${digits.slice(8, 12)} ${digits.slice(12, 16)}`;
    }
    return `${digits.slice(0, 4)} •••• •••• ${digits.slice(12, 16)}`;
  }

  formattedExpiry(): string {
    const mm = String(this._card?.expiryMonth ?? 1).padStart(2, '0');
    const yy = String((this._card?.expiryYear ?? 2030) % 100).padStart(2, '0');
    return `${mm}/${yy}`;
  }
}
