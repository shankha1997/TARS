import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { ApiService } from '../../core/api.service';
import { BrdUpload } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { FullDatePipe, TimeAgoPipe } from '../../shared/time-ago.pipe';

@Component({
  selector: 'app-brd-upload-history',
  imports: [EmptyStateComponent, IconComponent, SkeletonComponent, TimeAgoPipe, FullDatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card history">
      <div class="card-header">
        <div>
          <div class="card-title">Upload Audit History</div>
          <div class="card-subtitle tnum">{{ rows().length }} {{ rows().length === 1 ? 'upload' : 'uploads' }} · newest first</div>
        </div>
      </div>

      @if (loading()) {
        <app-skeleton [rows]="2" />
      } @else if (rows().length === 0) {
        <app-empty-state icon="fileText" title="No documents uploaded yet"
          description="Every SOP, BRD, PRD, or guide uploaded to this project is recorded here with page counts, chunks, and embedding mode." />
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Document</th><th class="tnum">Pages</th><th class="tnum">Chunks</th><th>Embeddings</th><th>Status</th><th>Uploaded</th></tr></thead>
            <tbody>
              @for (u of rows(); track u.uploadId) {
                <tr>
                  <td class="fill">
                    <div class="row doc"><app-icon name="fileText" [size]="14" class="muted" /><span class="cell-title truncate" [title]="u.fileName">{{ u.fileName }}</span></div>
                    @if (u.fileSizeBytes) { <div class="cell-sub tnum">{{ size(u.fileSizeBytes) }}</div> }
                    @if (u.status === 'Failed' && u.error) { <div class="cell-sub err" [title]="u.error">{{ u.error }}</div> }
                    @if (u.warnings.length) { <div class="cell-sub warn" [title]="u.warnings.join('\n')">{{ u.warnings.length }} warning{{ u.warnings.length === 1 ? '' : 's' }}: {{ u.warnings[0] }}</div> }
                  </td>
                  <td class="tnum nowrap">{{ u.pageCount ?? '—' }}@if (u.ocrPages) {<span class="muted">&nbsp;({{ u.ocrPages }} OCR)</span>}@if (u.skippedPages) {<span class="muted">&nbsp;· {{ u.skippedPages }} skipped</span>}</td>
                  <td class="tnum">{{ u.chunkCount ?? '—' }}</td>
                  <td>
                    @switch (u.embeddingMode) {
                      @case ('gemini') { <span class="pill success"><span class="dot"></span>Gemini</span> }
                      @case ('mock') { <span class="pill warning"><span class="dot"></span>Mock</span> }
                      @default { <span class="muted">—</span> }
                    }
                  </td>
                  <td>
                    @if (u.status === 'Failed') { <span class="pill danger"><span class="dot"></span>Failed</span> }
                    @else if (u.isCurrent) { <span class="pill success"><span class="dot"></span>Current</span> }
                    @else if (u.isReplaced) { <span class="pill"><span class="dot"></span>Replaced</span> }
                    @else { <span class="pill"><span class="dot"></span>Removed</span> }
                  </td>
                  <td class="nowrap small muted tnum" [title]="u.uploadedAt | fullDate">{{ u.uploadedAt | timeAgo }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </section>
  `,
  styles: [`
    .history { margin-top: 18px; }
    .doc { gap: 8px; min-width: 0; }
    .nowrap { white-space: nowrap; }
    .err { color: var(--danger); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .warn { color: var(--warning); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  `]
})
export class BrdUploadHistoryComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  readonly projectId = input.required<number>();
  readonly refresh = input(0);

  protected readonly rows = signal<BrdUpload[]>([]);
  protected readonly loading = signal(true);

  constructor() {
    effect(() => {
      const projectId = this.projectId();
      this.refresh();
      void this.load(projectId);
    });
  }

  private async load(projectId: number): Promise<void> {
    this.loading.set(true);
    try { this.rows.set(await this.api.brdUploads(projectId)); }
    catch (e) { this.toast.error('Could not load upload history', e); }
    finally { this.loading.set(false); }
  }

  protected size(b: number): string {
    return b < 1024 ? `${b} B` : b < 1024 * 1024 ? `${(b / 1024).toFixed(0)} KB` : `${(b / (1024 * 1024)).toFixed(1)} MB`;
  }
}
