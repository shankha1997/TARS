import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { ToastService } from '../core/toast.service';
import { IconComponent } from './icon.component';
import { HttpBadgeComponent } from './status-badge.component';

/** Dark terminal card for a captured cURL, with copy, HTTP status and an expandable response preview. */
@Component({
  selector: 'app-curl-viewer',
  imports: [IconComponent, HttpBadgeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (curl()) {
      <div class="terminal">
        <div class="terminal-bar">
          <span class="lights"><i></i><i></i><i></i></span>
          <span class="grow truncate">{{ label() }}</span>
          <app-http-badge [status]="status()" />
          <button type="button" class="btn-term" (click)="copy(curl()!)">
            <app-icon [name]="copied() ? 'check' : 'copy'" [size]="13" /> {{ copied() ? 'Copied' : 'Copy' }}
          </button>
        </div>
        <pre>{{ curl() }}</pre>
      </div>
      @if (preview()) {
        <button type="button" class="link-btn small row" style="margin-top:10px" (click)="showPreview.set(!showPreview())">
          <app-icon [name]="showPreview() ? 'chevronDown' : 'chevronRight'" [size]="14" /> Response preview
        </button>
        @if (showPreview()) { <pre class="code-block fade-in" style="margin-top:8px">{{ preview() }}</pre> }
      }
    } @else {
      <div class="code-block muted" style="text-align:center;padding:18px">{{ emptyText() }}</div>
    }
  `
})
export class CurlViewerComponent {
  private readonly toast = inject(ToastService);
  readonly curl = input<string | null | undefined>(null);
  readonly status = input<number | null | undefined>(null);
  readonly preview = input<string | null | undefined>(null);
  readonly label = input('bash · captured request');
  readonly emptyText = input('No API call was captured for this ticket.');
  protected readonly copied = signal(false);
  protected readonly showPreview = signal(false);

  protected async copy(text: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(true);
      this.toast.success('cURL copied to clipboard');
      setTimeout(() => this.copied.set(false), 1800);
    } catch {
      this.toast.error('Could not access the clipboard');
    }
  }
}
