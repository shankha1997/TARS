import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { IconComponent } from './icon.component';

/** Right-side slide-over panel. Body via default slot, footer via [drawer-footer]. */
@Component({
  selector: 'app-drawer',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'open() && closed.emit()' },
  template: `
    <div class="overlay-backdrop" [class.open]="open()" (click)="closed.emit()"></div>
    <aside class="drawer" [class.open]="open()" [style.--drawer-w]="width() + 'px'" role="dialog" aria-modal="true"
           [attr.aria-hidden]="!open()" [attr.aria-label]="title()">
      <header class="drawer-header">
        <div class="grow">
          <h2>{{ title() }}</h2>
          @if (subtitle()) { <p>{{ subtitle() }}</p> }
        </div>
        <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="closed.emit()" aria-label="Close"><app-icon name="x" /></button>
      </header>
      <div class="drawer-body"><ng-content /></div>
      <footer class="drawer-footer"><ng-content select="[drawer-footer]" /></footer>
    </aside>
  `
})
export class DrawerComponent {
  readonly open = input(false);
  readonly title = input('');
  readonly subtitle = input<string | null>(null);
  readonly width = input(560);
  readonly closed = output<void>();
}
