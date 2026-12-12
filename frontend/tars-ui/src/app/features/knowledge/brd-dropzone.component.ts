import { ChangeDetectionStrategy, Component, ElementRef, computed, input, output, signal, viewChild } from '@angular/core';
import { IconComponent } from '../../shared/icon.component';

const ACCEPT = ['.pdf', '.docx', '.md', '.txt'];
const MAX_BYTES = 30_000_000;
export const MAX_BATCH_FILES = 50;

/**
 * Multi-file drag-and-drop and browse staging area for SOP, BRD, PRD, and guide files.
 * Users can select or add up to 50 files across folders and upload them together in one batch.
 */
@Component({
  selector: 'app-brd-dropzone',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="dz" [class.over]="over()" [class.busy]="busy()" [class.compact]="compact()" role="button" tabindex="0"
         (click)="browse()" (keydown.enter)="browse()" (keydown.space)="browse(); $event.preventDefault()"
         (dragover)="onDragOver($event)" (dragleave)="over.set(false)" (drop)="onDrop($event)"
         [attr.aria-label]="'Select up to 50 documents for ' + label()">
      <input #file type="file" hidden multiple [accept]="accept" (change)="onPick($event)" />
      @if (busy()) {
        <span class="spinner" style="color:var(--focus)"></span>
        <div class="grow">
          <div class="small strong">
            @if (progress() !== null && progress()! < 100) {
              Uploading {{ queued().length }} {{ queued().length === 1 ? 'document' : 'documents' }} ({{ progress() }}%)…
            } @else {
              Extracting text, visuals &amp; embeddings for {{ queued().length }} {{ queued().length === 1 ? 'document' : 'documents' }}…
            }
          </div>
          <div class="xs muted">Chunking sections, running OCR where needed, and indexing vectors in one batch.</div>
          @if (progress() !== null) {
            <div class="batch-progress"><span class="batch-progress-fill" [style.width.%]="progress()"></span></div>
          }
        </div>
      } @else {
        <div class="dz-icon"><app-icon name="upload" [size]="18" /></div>
        <div class="grow">
          <div class="small">
            <span class="strong">{{ queued().length > 0 ? 'Add more documents to batch' : (compact() ? 'Select SOP, BRD, PRD or Guide files' : 'Drop SOP, BRD, PRD or Guide files here') }}</span>
            <span class="muted">&nbsp;or click to browse</span>
          </div>
          <div class="xs muted">PDF, DOCX, Markdown or TXT · Select up to {{ maxFiles }} files altogether (max 30 MB per file · same filename replaces existing)</div>
        </div>
        <span class="code-chip tnum">{{ queued().length }} / {{ maxFiles }}</span>
      }
    </div>

    @if (queued().length > 0) {
      <div class="batch-panel">
        <div class="batch-head">
          <div class="small strong tnum">
            Selected Batch: {{ queued().length }} / {{ maxFiles }} {{ queued().length === 1 ? 'file' : 'files' }}
            <span class="xs muted">({{ formatSize(totalBytes()) }})</span>
          </div>
          <div class="batch-actions">
            <button type="button" class="btn btn-ghost btn-sm" (click)="clearQueue()" [disabled]="busy()">Clear All</button>
            <button type="button" class="btn btn-secondary btn-sm" (click)="browse()" [disabled]="busy() || queued().length >= maxFiles">
              <app-icon name="plus" [size]="13" /> Add More
            </button>
            <button type="button" class="btn btn-primary btn-sm" (click)="submitBatch()" [disabled]="busy()">
              @if (busy()) { <span class="spinner"></span> } @else { <app-icon name="upload" [size]="13" /> }
              Upload {{ queued().length }} {{ queued().length === 1 ? 'File' : 'Files' }}
            </button>
          </div>
        </div>

        <ul class="batch-list" aria-label="Selected files ready for upload">
          @for (f of queued(); track f.name) {
            <li class="batch-item">
              <span class="code-chip">{{ extOf(f.name) }}</span>
              <span class="small truncate grow" [title]="f.name">{{ f.name }}</span>
              <span class="xs muted tnum nowrap">{{ formatSize(f.size) }}</span>
              <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="removeFile(f.name)"
                      [disabled]="busy()" [attr.aria-label]="'Remove ' + f.name" title="Remove from batch">
                <app-icon name="x" [size]="13" />
              </button>
            </li>
          }
        </ul>
      </div>
    }

    @if (error()) { <div class="field-error batch-error">{{ error() }}</div> }
  `,
  styles: [`
    .dz { display: flex; align-items: center; gap: 14px; padding: 20px 22px; border: 1.5px dashed var(--border-hover); border-radius: var(--r-md); background: var(--subtle); cursor: pointer; transition: border-color .16s, background .16s; }
    .dz.compact { padding: 14px 18px; }
    .dz:hover, .dz:focus-visible { border-color: var(--accent); background: var(--accent-softer); outline: none; }
    .dz.over { border-color: var(--accent); background: var(--accent-soft); }
    .dz.busy { cursor: progress; border-style: solid; border-color: var(--accent-border); background: var(--accent-softer); }
    .dz-icon { width: 38px; height: 38px; border-radius: 10px; display: grid; place-items: center; background: var(--surface); border: 1px solid var(--border); color: var(--accent); flex: none; }
    .batch-progress { height: 5px; border-radius: 999px; background: var(--subtle-2); margin-top: 8px; overflow: hidden; }
    .batch-progress-fill { display: block; height: 100%; background: var(--accent-gradient); transition: width .2s var(--ease); }
    .batch-panel { margin-top: 12px; border: 1px solid var(--border); border-radius: var(--r-md); background: var(--surface); overflow: hidden; }
    .batch-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; padding: 10px 14px; background: var(--subtle); border-bottom: 1px solid var(--border); }
    .batch-actions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
    .batch-list { list-style: none; margin: 0; padding: 0; max-height: 210px; overflow-y: auto; }
    .batch-item { display: flex; align-items: center; gap: 10px; padding: 8px 14px; border-top: 1px solid var(--border); min-width: 0; }
    .batch-item:first-child { border-top: 0; }
    .batch-error { margin-top: 8px; }
  `]
})
export class BrdDropzoneComponent {
  readonly busy = input(false);
  readonly compact = input(false);
  readonly label = input('project');
  readonly progress = input<number | null>(null);
  readonly filesSelected = output<File[]>();

  protected readonly maxFiles = MAX_BATCH_FILES;
  protected readonly accept = ACCEPT.join(',');
  protected readonly over = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly queued = signal<File[]>([]);
  protected readonly totalBytes = computed(() => this.queued().reduce((sum, f) => sum + f.size, 0));
  private readonly fileInput = viewChild.required<ElementRef<HTMLInputElement>>('file');

  protected browse(): void { if (!this.busy()) this.fileInput().nativeElement.click(); }
  protected onDragOver(e: DragEvent): void { e.preventDefault(); if (!this.busy()) this.over.set(true); }

  protected onDrop(e: DragEvent): void {
    e.preventDefault();
    this.over.set(false);
    if (e.dataTransfer?.files?.length) this.stageFiles(Array.from(e.dataTransfer.files));
  }

  protected onPick(e: Event): void {
    const el = e.target as HTMLInputElement;
    if (el.files?.length) this.stageFiles(Array.from(el.files));
    el.value = '';
  }

  protected removeFile(name: string): void {
    if (this.busy()) return;
    this.queued.update(list => list.filter(f => f.name.toLowerCase() !== name.toLowerCase()));
    this.error.set(null);
  }

  clearQueue(): void {
    this.queued.set([]);
    this.error.set(null);
  }

  protected submitBatch(): void {
    const files = this.queued();
    if (this.busy() || files.length === 0) return;
    if (files.length > MAX_BATCH_FILES) {
      this.error.set(`Upper limit is ${MAX_BATCH_FILES} files per upload.`);
      return;
    }
    this.error.set(null);
    this.filesSelected.emit(files);
  }

  protected extOf(name: string): string {
    const dot = name.lastIndexOf('.');
    return dot >= 0 ? name.slice(dot + 1).toUpperCase() : 'FILE';
  }

  protected formatSize(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  private stageFiles(files: File[]): void {
    if (this.busy() || files.length === 0) return;

    const current = [...this.queued()];
    const byKey = new Map<string, number>();
    current.forEach((f, idx) => byKey.set(f.name.toLowerCase(), idx));

    const errors: string[] = [];
    let skippedLimit = 0;

    for (const f of files) {
      const dot = f.name.lastIndexOf('.');
      const ext = dot >= 0 ? f.name.slice(dot).toLowerCase() : '';
      if (!ACCEPT.includes(ext)) {
        errors.push(`"${f.name}" has unsupported format (${ext || 'unknown'}). Use PDF, DOCX, MD or TXT.`);
        continue;
      }
      if (f.size === 0) {
        errors.push(`"${f.name}" is empty.`);
        continue;
      }
      if (f.size > MAX_BYTES) {
        errors.push(`"${f.name}" exceeds the 30 MB limit.`);
        continue;
      }

      const key = f.name.toLowerCase();
      const existingIdx = byKey.get(key);
      if (existingIdx !== undefined) {
        current[existingIdx] = f;
        continue;
      }

      if (current.length >= MAX_BATCH_FILES) {
        skippedLimit++;
        continue;
      }

      byKey.set(key, current.length);
      current.push(f);
    }

    if (skippedLimit > 0) {
      errors.unshift(`Upper limit is ${MAX_BATCH_FILES} files per batch (kept ${current.length}; skipped ${skippedLimit} extra file${skippedLimit === 1 ? '' : 's'}).`);
    }

    this.queued.set(current);
    this.error.set(errors.length > 0 ? errors.join(' ') : null);
  }
}
