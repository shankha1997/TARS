import { ChangeDetectionStrategy, Component, ElementRef, input, output, signal, viewChild } from '@angular/core';
import { IconComponent } from '../../shared/icon.component';

const ACCEPT = ['.pdf', '.docx', '.md', '.txt'];

/** Dashed drag-and-drop target for BRD/PRD documents. */
@Component({
  selector: 'app-brd-dropzone',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="dz" [class.over]="over()" [class.busy]="busy()" [class.compact]="compact()" role="button" tabindex="0"
         (click)="browse()" (keydown.enter)="browse()" (keydown.space)="browse(); $event.preventDefault()"
         (dragover)="onDragOver($event)" (dragleave)="over.set(false)" (drop)="onDrop($event)"
         [attr.aria-label]="'Upload a BRD, SOP or PRD for ' + label()">
      <input #file type="file" hidden [accept]="accept" (change)="onPick($event)" />
      @if (busy()) {
        <span class="spinner" style="color:var(--focus)"></span>
        <div class="grow"><div class="small strong">Extracting & embedding {{ pendingName() }}…</div><div class="xs muted">Chunking ~450 words with overlap and generating vectors.</div></div>
      } @else {
        <div class="dz-icon"><app-icon name="upload" [size]="16" /></div>
        <div class="grow">
          <div class="small"><span class="strong">{{ compact() ? 'Add another document' : 'Drop a BRD, SOP or PRD here' }}</span><span class="muted">&nbsp;or click to browse</span></div>
          <div class="xs muted">PDF, DOCX, Markdown or TXT · a file with the same name replaces that document</div>
        </div>
      }
    </div>
    @if (error()) { <div class="field-error" style="margin-top:6px">{{ error() }}</div> }
  `,
  styles: [`
    .dz { display: flex; align-items: center; gap: 12px; padding: 16px; border: 1.5px dashed var(--border-hover); border-radius: var(--r-md); background: var(--surface-hover); cursor: pointer; transition: border-color .16s, background .16s; }
    .dz.compact { padding: 10px 14px; }
    .dz:hover, .dz:focus-visible { border-color: var(--accent); background: var(--accent-softer); outline: none; }
    .dz.over { border-color: var(--accent); background: var(--accent-soft); }
    .dz.busy { cursor: progress; border-style: solid; border-color: var(--accent-border); background: var(--accent-softer); }
    .dz-icon { width: 32px; height: 32px; border-radius: 8px; display: grid; place-items: center; background: var(--surface); border: 1px solid var(--border); color: var(--ink-2); flex: none; }
  `]
})
export class BrdDropzoneComponent {
  readonly busy = input(false);
  readonly compact = input(false);
  readonly label = input('module');
  readonly fileSelected = output<File>();
  protected readonly accept = ACCEPT.join(',');
  protected readonly over = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly pendingName = signal('');
  private readonly fileInput = viewChild.required<ElementRef<HTMLInputElement>>('file');

  protected browse(): void { if (!this.busy()) this.fileInput().nativeElement.click(); }

  protected onDragOver(e: DragEvent): void { e.preventDefault(); if (!this.busy()) this.over.set(true); }

  protected onDrop(e: DragEvent): void {
    e.preventDefault();
    this.over.set(false);
    const f = e.dataTransfer?.files?.[0];
    if (f) this.handle(f);
  }

  protected onPick(e: Event): void {
    const el = e.target as HTMLInputElement;
    const f = el.files?.[0];
    if (f) this.handle(f);
    el.value = '';
  }

  private handle(f: File): void {
    if (this.busy()) return;
    const ext = f.name.slice(f.name.lastIndexOf('.')).toLowerCase();
    if (!ACCEPT.includes(ext)) { this.error.set(`“${ext}” is not supported. Use PDF, DOCX, MD or TXT.`); return; }
    if (f.size > 25 * 1024 * 1024) { this.error.set('The file is larger than 25 MB.'); return; }
    this.error.set(null);
    this.pendingName.set(f.name);
    this.fileSelected.emit(f);
  }
}
