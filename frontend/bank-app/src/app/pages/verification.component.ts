import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../core/auth.service';
import { SignalrService } from '../core/signalr.service';

@Component({
  selector: 'app-verification',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1.15rem">
      <div>
        <h1>Identity Verification (KYC)</h1>
        <p class="muted" style="margin:0">Upload your ID document for automated AI verification and email confirmation.</p>
      </div>
      <span class="badge" [class.ok]="auth.user()?.isVerified" [class.warn]="!auth.user()?.isVerified">
        Current Status: {{ auth.user()?.verificationStatus }}
      </span>
    </div>

    <div class="card" style="margin-bottom:1.15rem">
      <div class="pipeline">
        <div class="step"><strong>1. Upload</strong><span>Passport / National ID</span></div>
        <div class="arrow">→</div>
        <div class="step"><strong>2. Secure Vault</strong><span>Encrypted Document Storage</span></div>
        <div class="arrow">→</div>
        <div class="step"><strong>3. Automated Review</strong><span>AI Document &amp; Face Check</span></div>
        <div class="arrow">→</div>
        <div class="step"><strong>4. Verified</strong><span>Badge + Email Alert</span></div>
      </div>
    </div>

    <div class="alert ok" *ngIf="msg()">{{ msg() }}</div>
    <div class="alert error" *ngIf="err()">{{ err() }}</div>

    <div class="grid-2">
      <section class="card">
        <h2>Submit Documents</h2>
        <form (ngSubmit)="submit()">
          <div class="field">
            <label for="v-doc">Identity Document (PNG / JPEG / WebP)</label>
            <input id="v-doc" type="file" accept="image/*" (change)="onDoc($event)" required>
            <img *ngIf="docPreview()" [src]="docPreview()" alt="Document preview" class="preview-img">
          </div>
          <div class="field">
            <label for="v-selfie">Selfie Photo (Optional)</label>
            <input id="v-selfie" type="file" accept="image/*" (change)="onSelfie($event)">
            <img *ngIf="selfiePreview()" [src]="selfiePreview()" alt="Selfie preview" class="preview-img">
          </div>
          <button type="submit" class="btn-gold" [disabled]="busy()" style="width:100%">
            {{ busy() ? 'Uploading to Blob Vault...' : 'Submit for AI Verification' }}
          </button>
        </form>
      </section>

      <section class="card">
        <div class="between" style="margin-bottom:0.85rem">
          <h2 style="margin:0">Submission History</h2>
          <button type="button" class="sm" (click)="load()">Refresh</button>
        </div>
        <div style="display:flex;flex-direction:column;gap:0.75rem">
          <div *ngFor="let r of requests()" class="card-subtle">
            <div class="between">
              <strong class="mono">#{{ r.id.slice(0, 8) }}</strong>
              <span class="badge" [class.ok]="r.status === 'Verified'" [class.warn]="r.status === 'Pending'" [class.bad]="r.status === 'Rejected'">
                {{ r.status }}
              </span>
            </div>
            <p style="margin:0.45rem 0;font-size:0.88rem">{{ r.resultNotes }}</p>
            <div class="confidence-bar">
              <div class="confidence-fill" [style.width.%]="(r.confidenceScore * 100)"></div>
            </div>
            <div class="between muted" style="font-size:0.78rem;margin-top:0.35rem">
              <span>AI Confidence: {{ (r.confidenceScore * 100) | number:'1.0-0' }}%</span>
              <span>{{ r.createdAtUtc | date:'MMM d, HH:mm' }}</span>
            </div>
          </div>
          <p class="muted" *ngIf="requests().length === 0">No verification submissions yet.</p>
        </div>
      </section>
    </div>
  `,
  styles: [`
    .pipeline { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 0.75rem; }
    .step { display: flex; flex-direction: column; gap: 0.1rem; }
    .step span { color: var(--muted); font-size: 0.8rem; }
    .arrow { color: var(--gold); font-weight: 800; font-size: 1.2rem; }
    .preview-img { margin-top: 0.5rem; max-height: 160px; max-width: 100%; border-radius: 10px; border: 1px solid var(--border); object-fit: contain; }
    .confidence-bar { height: 7px; border-radius: 999px; background: var(--bg-elevated); overflow: hidden; }
    .confidence-fill { height: 100%; background: linear-gradient(90deg, #f59e0b, #10b981); }
  `]
})
export class VerificationComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly auth = inject(AuthService);
  private readonly signalr = inject(SignalrService);
  private readonly destroyRef = inject(DestroyRef);

  readonly requests = signal<any[]>([]);
  readonly msg = signal<string | null>(null);
  readonly err = signal<string | null>(null);
  readonly busy = signal(false);
  readonly docPreview = signal<string | null>(null);
  readonly selfiePreview = signal<string | null>(null);

  docFile: File | null = null;
  selfieFile: File | null = null;

  ngOnInit() {
    this.load();
    this.signalr.notificationReceived$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(n => {
        if (n.category === 'Verification') {
          this.load();
        }
      });
  }

  load() {
    this.http.get<any[]>('/api/verification/me').subscribe(r => this.requests.set(r));
    this.auth.refreshMe().subscribe();
  }

  onDoc(e: Event) {
    this.docFile = (e.target as HTMLInputElement).files?.[0] ?? null;
    this.docPreview.set(this.docFile ? URL.createObjectURL(this.docFile) : null);
  }

  onSelfie(e: Event) {
    this.selfieFile = (e.target as HTMLInputElement).files?.[0] ?? null;
    this.selfiePreview.set(this.selfieFile ? URL.createObjectURL(this.selfieFile) : null);
  }

  submit() {
    if (!this.docFile) { this.err.set('Please select a document image.'); return; }
    this.msg.set(null); this.err.set(null); this.busy.set(true);

    const user = this.auth.user();
    const form = new FormData();
    form.append('documentImage', this.docFile);
    if (this.selfieFile) form.append('selfieImage', this.selfieFile);
    if (user) {
      form.append('firstName', user.firstName);
      form.append('lastName', user.lastName);
      form.append('dateOfBirth', user.dateOfBirth);
    }

    this.http.post<any>('/api/verification/submit', form).subscribe({
      next: () => {
        this.busy.set(false);
        this.msg.set('Submitted! Automated verification is in progress.');
        setTimeout(() => this.load(), 1800);
      },
      error: e => { this.busy.set(false); this.err.set(e.error?.error ?? 'Upload failed'); }
    });
  }
}
