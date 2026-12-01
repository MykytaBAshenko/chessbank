import { Component, ElementRef, OnInit, ViewChild, inject, signal } from '@angular/core';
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
          <thead><tr><th>User</th><th>Email</th><th>Status</th><th>Confidence</th><th>Notes</th><th>Actions</th></tr></thead>
          <tbody>
            <tr *ngFor="let v of items()">
              <td data-label="User">{{ v.firstName }} {{ v.lastName }}</td>
              <td data-label="Email">{{ v.userEmail }}</td>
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
            <tr *ngIf="items().length === 0"><td colspan="6" class="muted">No verification submissions yet.</td></tr>
          </tbody>
        </table>
      </div>
    </section>

    <dialog #docDialog aria-labelledby="dlg-ver-title">
      <ng-container *ngIf="selected() as s">
        <h1 id="dlg-ver-title" style="margin-top:0">Verification {{ s.id.slice(0, 8) }}</h1>
        <p>{{ s.firstName }} {{ s.lastName }} (DOB: {{ s.dateOfBirth }})</p>
        <img *ngIf="previewUrl()" [src]="previewUrl()" alt="Uploaded identity document" style="max-width:100%;max-height:320px;border-radius:8px;border:1px solid var(--border)">
        <pre style="white-space:pre-wrap;font-size:0.8rem">{{ s.analysisJson }}</pre>
        <form method="dialog"><button autofocus>Close</button></form>
      </ng-container>
    </dialog>
  `
})
export class AdminVerificationsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  @ViewChild('docDialog') docDialog!: ElementRef<HTMLDialogElement>;

  readonly items = signal<any[]>([]);
  readonly selected = signal<any | null>(null);
  readonly previewUrl = signal<string | null>(null);

  ngOnInit() { this.load(); }

  load() {
    this.http.get<any[]>('/api/admin/verifications').subscribe(list => this.items.set(list));
  }

  inspect(v: any) {
    this.selected.set(v);
    this.previewUrl.set(null);
    this.http.get(`/api/admin/verifications/${v.id}/blob/document`, { responseType: 'blob' }).subscribe({
      next: blob => this.previewUrl.set(URL.createObjectURL(blob)),
      error: () => {}
    });
    this.docDialog.nativeElement.showModal();
  }

  review(id: string, approved: boolean) {
    const notes = approved ? 'Approved by administrator' : 'Rejected by administrator';
    this.http.post(`/api/admin/verifications/${id}/review`, { approved, notes }).subscribe(() => this.load());
  }
}
