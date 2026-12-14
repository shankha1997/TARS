import { ChangeDetectionStrategy, Component, ElementRef, computed, input, output, signal, viewChild } from '@angular/core';
import { IconComponent } from '../../../shared/components/icon/icon.component';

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
  templateUrl: './brd-dropzone.component.html',
  styleUrl: './brd-dropzone.component.scss'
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

  protected browse(): void {
    if (!this.busy()) this.fileInput().nativeElement.click();
  }

  protected onDragOver(e: DragEvent): void {
    e.preventDefault();
    if (!this.busy()) this.over.set(true);
  }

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
