import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { ApiService } from '../../core/api.service';
import { BrdUpload, ProjectModule } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { FullDatePipe, TimeAgoPipe } from '../../shared/time-ago.pipe';

/** Upload history for a project's modules: every BRD/PRD upload attempt, newest first (spec brd-upload-log). */
@Component({
  selector: 'app-brd-upload-history',
  imports: [EmptyStateComponent, IconComponent, SkeletonComponent, TimeAgoPipe, FullDatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card history">
      <div class="card-header">
        <div>
          <div class="card-title">Upload history</div>
          <div class="card-subtitle tnum">{{ rows().length }} {{ rows().length === 1 ? 'upload' : 'uploads' }} · every attempt, newest first</div>
        </div>
        @if (modules().length > 1) {
          <select class="select filter" (change)="moduleFilter.set(+$any($event.target).value || null)" aria-label="Filter uploads by module">
            <option value="">All modules</option>
            @for (m of modules(); track m.moduleId) { <option [value]="m.moduleId" [selected]="m.moduleId === moduleFilter()">{{ m.moduleName }}</option> }
          </select>
        }
      </div>

      @if (loading()) {
        <app-skeleton [rows]="2" />
      } @else if (rows().length === 0) {
        <app-empty-state icon="fileText" title="No documents uploaded yet"
          description="Each BRD, SOP or PRD you drop on a module above is listed here with its pages, chunks and whether it was indexed." />
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Document</th><th>Module</th><th class="tnum">Pages</th><th class="tnum">Chunks</th><th>Embeddings</th><th>Status</th><th>Uploaded</th></tr></thead>
            <tbody>
              @for (u of rows(); track u.uploadId) {
                <tr>
                  <td class="fill">
                    <div class="row doc"><app-icon name="fileText" [size]="14" class="muted" /><span class="cell-title truncate" [title]="u.fileName">{{ u.fileName }}</span></div>
                    @if (u.fileSizeBytes) { <div class="cell-sub tnum">{{ size(u.fileSizeBytes) }}</div> }
                    @if (u.status === 'Failed' && u.error) { <div class="cell-sub err" [title]="u.error">{{ u.error }}</div> }
                    @if (u.warnings.length) { <div class="cell-sub warn" [title]="u.warnings.join('\\n')">{{ u.warnings.length }} warning{{ u.warnings.length === 1 ? '' : 's' }}: {{ u.warnings[0] }}</div> }
                  </td>
                  <td class="nowrap" data-label="Module">{{ u.moduleName }}</td>
                  <td class="tnum nowrap" data-label="Pages">{{ u.pageCount ?? '—' }}@if (u.ocrPages) {<span class="muted">&nbsp;({{ u.ocrPages }} OCR)</span>}@if (u.skippedPages) {<span class="muted">&nbsp;· {{ u.skippedPages }} skipped</span>}</td>
                  <td class="tnum" data-label="Chunks">{{ u.chunkCount ?? '—' }}</td>
                  <td data-label="Embeddings">
                    @switch (u.embeddingMode) {
                      @case ('gemini') { <span class="pill success"><span class="dot"></span>Gemini</span> }
                      @case ('mock') { <span class="pill warning" title="Indexed while Gemini was unavailable: retrieval falls back to keyword matching. Re-upload when Gemini is live."><span class="dot"></span>Mock</span> }
                      @default { <span class="muted">—</span> }
                    }
                  </td>
                  <td data-label="Status">
                    @if (u.status === 'Failed') { <span class="pill danger"><span class="dot"></span>Failed</span> }
                    @else if (u.isCurrent) { <span class="pill success"><span class="dot"></span>Current</span> }
                    @else if (u.isReplaced) { <span class="pill" title="A newer upload of the same file is in use"><span class="dot"></span>Replaced</span> }
                    @else { <span class="pill" title="This document was removed from the module"><span class="dot"></span>Removed</span> }
                  </td>
                  <td class="nowrap small muted tnum" data-label="Uploaded" [title]="u.uploadedAt | fullDate">{{ u.uploadedAt | timeAgo }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </section>
  `,
  styles: [`
    .history { margin-top: 16px; }
    .filter { width: auto; max-width: 220px; }
    .doc { gap: 8px; min-width: 0; }
    .nowrap { white-space: nowrap; }
    .err { color: var(--danger); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .warn { color: var(--warning); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    @media (max-width: 720px) {
      thead { display: none; }
      .table, tbody, tr, td { display: block; width: 100%; }
      .table td.fill { max-width: none; min-width: 0; }
      tr { padding: 10px 0; border-bottom: 1px solid var(--border); }
      .table td { border: 0; padding: 4px 16px; }
      td[data-label]::before { content: attr(data-label); display: inline-block; min-width: 92px; color: var(--ink-3); font-size: 12px; }
    }
  `]
})
export class BrdUploadHistoryComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  readonly projectId = input.required<number>();
  readonly modules = input<ProjectModule[]>([]);
  /** Bump to reload (e.g. after an upload). */
  readonly refresh = input(0);

  protected readonly rows = signal<BrdUpload[]>([]);
  protected readonly loading = signal(true);
  protected readonly moduleFilter = signal<number | null>(null);

  constructor() {
    effect(() => {
      const projectId = this.projectId();
      const moduleId = this.moduleFilter();
      this.refresh();
      void this.load(projectId, moduleId);
    });
  }

  private async load(projectId: number, moduleId: number | null): Promise<void> {
    try { this.rows.set(await this.api.brdUploads(projectId, moduleId)); }
    catch (e) { this.toast.error('Could not load the upload history', e); }
    finally { this.loading.set(false); }
  }

  protected size(bytes: number): string {
    return bytes >= 1048576 ? `${(bytes / 1048576).toFixed(1)} MB` : bytes >= 1024 ? `${Math.round(bytes / 1024)} KB` : `${bytes} B`;
  }
}
