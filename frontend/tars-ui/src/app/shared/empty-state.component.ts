import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconComponent, IconName } from './icon.component';

@Component({
  selector: 'app-empty-state',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="empty-state fade-in">
      <div class="icon-wrap"><app-icon [name]="icon()" [size]="22" /></div>
      <h3>{{ title() }}</h3>
      @if (description()) { <p>{{ description() }}</p> }
      <div class="actions"><ng-content /></div>
    </div>
  `
})
export class EmptyStateComponent {
  readonly icon = input<IconName>('inbox');
  readonly title = input.required<string>();
  readonly description = input<string | null>(null);
}
