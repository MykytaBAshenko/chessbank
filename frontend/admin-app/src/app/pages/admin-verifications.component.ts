import { Component, DestroyRef, ElementRef, OnInit, ViewChild, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient } from '@angular/common/http';

@Component({
  selector: 'app-admin-verifications',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="between" style="margin-bottom:1rem">
      <h1 style="margin:0">Identity Verifications</h1>
      <button type="button" class="sm" (click)="load()">Refresh</button>
    </div>

    <section class="card">
      <div class="table-wrapper" tabindex="0" role="region" aria-label="Verification requests">
        <table>
          <thead><tr><th>User</th><th>Email</th><th>Photos</th><th>Status</th><th>Confidence</th><th>Notes</th><th>Actions</th></tr></thead>
          <tbody>
            <tr *ngFor="let v of items()">
              <td data-label="User">{{ v.firstName }} {{ v.lastName }}</td>
              <td data-label="Email">{{ v.userEmail }}</td>
              <td data-label="Photos">
                <span class="badge" [class.ok]="!!v.selfieBlobName" [class.warn]="!v.selfieBlobName">
                  {{ v.selfieBlobName ? 'ID + Selfie' : 'ID only' }}
                </span>
              </td>
              <td data-label="Status"><span class="badge" [class.ok]="v.status === 'Verified'" [class.warn]="v.status === 'Pending'" [class.bad]="v.status === 'Rejected'">{{ v.status }}</span></td>
              <td data-label="Confidence">{{ (v.confidenceScore * 100) | number:'1.0-0' }}%</td>
              <td data-label="Notes">{{ v.resultNotes }}</td>
              <td data-label="Actions">
                <div class="row">
                  <button type="button" class="sm" (click)="inspect(v)">Inspect</button>
                  <button type="button" class="sm primary" (click)="review(v.id, true)">Approve</button>
                  <button type="button" class="sm danger" (click)="review(v.id, false)">Reject</button>
                </div>
              </td>
            </tr>
            <tr *ngIf="items().length === 0"><td colspan="7" class="muted">No verification submissions yet.</td></tr>
          </tbody>
        </table>
      </div>
    </section>

    <dialog #docDialog aria-labelledby="dlg-ver-title" class="ver-dialog">
      <ng-container *ngIf="selected() as s">
        <div class="between" style="margin-bottom:0.5rem">
          <h1 id="dlg-ver-title" style="margin:0">Verification {{ s.id.slice(0, 8) }}</h1>
          <span class="badge" [class.ok]="s.status === 'Verified'" [class.warn]="s.status === 'Pending'" [class.bad]="s.status === 'Rejected'">
            {{ s.status }}
          </span>
        </div>
        <p class="muted" style="margin-top:0">
          <strong>{{ s.firstName }} {{ s.lastName }}</strong>
          <span *ngIf="s.dateOfBirth"> · DOB: {{ s.dateOfBirth }}</span>
          <span> · {{ s.userEmail }}</span>
        </p>

        <div class="photo-grid">
          <div class="photo-pane">
            <div class="photo-label">Identity Document</div>
            <img *ngIf="previewUrl()" [src]="previewUrl()" alt="Uploaded identity document" class="ver-img">
            <div *ngIf="!previewUrl() && loadingDoc()" class="muted photo-empty">Loading document photo...</div>
            <div *ngIf="!previewUrl() && !loadingDoc()" class="muted photo-empty">Document image unavailable.</div>
          </div>

          <div class="photo-pane">
            <div class="photo-label">Selfie Photo</div>
            <img *ngIf="selfieUrl()" [src]="selfieUrl()" alt="Uploaded selfie photo" class="ver-img">
            <div *ngIf="!selfieUrl() && loadingSelfie()" class="muted photo-empty">Loading selfie photo...</div>
            <div *ngIf="!selfieUrl() && !loadingSelfie() && !s.selfieBlobName" class="muted photo-empty">No selfie uploaded.</div>
            <div *ngIf="!selfieUrl() && !loadingSelfie() && s.selfieBlobName" class="muted photo-empty">Selfie image unavailable.</div>
          </div>
        </div>

        <pre class="analysis-pre">{{ s.analysisJson }}</pre>
        <div class="between" style="margin-top:0.85rem">
          <div class="row">
            <button type="button" class="sm primary" (click)="review(s.id, true); docDialog.close()">Approve</button>
            <button type="button" class="sm danger" (click)="review(s.id, false); docDialog.close()">Reject</button>
          </div>
          <form method="dialog"><button autofocus>Close</button></form>
        </div>
      </ng-container>
    </dialog>
  `,
  styles: [`
    .ver-dialog { width: min(92vw, 820px); max-width: 820px; }
    .photo-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.9rem; margin: 0.75rem 0; }
    .photo-pane {
      background: var(--bg-elevated);
      border: 1px solid var(--border);
      border-radius: 10px;
      padding: 0.65rem;
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }
    .photo-label { font-size: 0.76rem; font-weight: 700; text-transform: uppercase; letter-spacing: 0.05em; color: var(--muted); }
    .ver-img { width: 100%; max-height: 300px; object-fit: contain; border-radius: 8px; background: rgba(0, 0, 0, 0.2); }
    .photo-empty { min-height: 140px; display: grid; place-items: center; font-size: 0.85rem; }
    .analysis-pre { white-space: pre-wrap; font-size: 0.8rem; margin: 0.5rem 0 0; }
    @media (max-width: 700px) { .photo-grid { grid-template-columns: 1fr; } }
  `]
})
export class AdminVerificationsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('docDialog') docDialog!: ElementRef<HTMLDialogElement>;

  readonly items = signal<any[]>([]);
  readonly selected = signal<any | null>(null);
  readonly previewUrl = signal<string | null>(null);
  readonly selfieUrl = signal<string | null>(null);
  readonly loadingDoc = signal(false);
  readonly loadingSelfie = signal(false);

  constructor() {
    this.destroyRef.onDestroy(() => this.revokePreviews());
  }

  ngOnInit() { this.load(); }

  load() {
    this.http.get<any[]>('/api/admin/verifications').subscribe(list => this.items.set(list));
  }

  inspect(v: any) {
    this.revokePreviews();
    this.selected.set(v);
    this.loadingDoc.set(true);
    this.loadingSelfie.set(Boolean(v.selfieBlobName));

    this.http.get(`/api/admin/verifications/${v.id}/blob/document`, { responseType: 'blob' }).subscribe({
      next: blob => {
        this.loadingDoc.set(false);
        this.previewUrl.set(URL.createObjectURL(blob));
      },
      error: () => { this.loadingDoc.set(false); }
    });

    if (v.selfieBlobName) {
      this.http.get(`/api/admin/verifications/${v.id}/blob/selfie`, { responseType: 'blob' }).subscribe({
        next: blob => {
          this.loadingSelfie.set(false);
          this.selfieUrl.set(URL.createObjectURL(blob));
        },
        error: () => { this.loadingSelfie.set(false); }
      });
    }

    this.docDialog.nativeElement.showModal();
  }

  review(id: string, approved: boolean) {
    const notes = approved ? 'Approved by administrator' : 'Rejected by administrator';
    this.http.post(`/api/admin/verifications/${id}/review`, { approved, notes }).subscribe(() => this.load());
  }

  private revokePreviews() {
    const doc = this.previewUrl();
    if (doc) URL.revokeObjectURL(doc);
    const selfie = this.selfieUrl();
    if (selfie) URL.revokeObjectURL(selfie);
    this.previewUrl.set(null);
    this.selfieUrl.set(null);
  }
}
