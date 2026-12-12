import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IconComponent } from './icon.component';

@Component({
  selector: 'app-lightbox',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'src() && closed.emit()' },
  template: `
    @if (src()) {
      <div class="lb fade-in" (click)="closed.emit()" role="dialog" aria-modal="true" [attr.aria-label]="caption() || 'Document visual'">
        <div class="lb-bar" (click)="$event.stopPropagation()">
          <span class="truncate">{{ caption() }}</span>
          <a class="btn btn-sm btn-secondary" [href]="src()" target="_blank" rel="noopener"><app-icon name="external" [size]="13" /> Open</a>
          <button class="btn btn-sm btn-secondary btn-icon" (click)="closed.emit()" aria-label="Close"><app-icon name="x" [size]="14" /></button>
        </div>
        <img [src]="src()" [alt]="caption()" (click)="$event.stopPropagation()" />
      </div>
    }
  `,
  styles: [`
    .lb { position: fixed; inset: 0; z-index: 80; background: var(--scrim-strong); display: flex; flex-direction: column; align-items: center; justify-content: center; padding: 64px 24px 24px; cursor: zoom-out; }
    .lb-bar { position: absolute; top: 14px; left: 24px; right: 24px; display: flex; align-items: center; gap: 8px; color: var(--terminal-ink); font-size: 13px; cursor: default; }
    .lb-bar span { flex: 1; }
    img { max-width: 100%; max-height: 100%; border-radius: 10px; border: 1px solid var(--border-hover); box-shadow: var(--shadow-overlay); background: var(--thumb-bg); cursor: default; }
  `]
})
export class LightboxComponent {
  readonly src = input<string | null>(null);
  readonly caption = input('');
  readonly closed = output<void>();
}
