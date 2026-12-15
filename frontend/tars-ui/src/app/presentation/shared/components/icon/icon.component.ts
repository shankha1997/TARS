import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ICON_PATHS, IconName } from '../../../../domain/models';
import { UI_SCALE } from '../../../../core/config/ui-scale';

export type { IconName };

@Component({
  selector: 'app-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'icon', 'aria-hidden': 'true' },
  templateUrl: './icon.component.html',
  styleUrl: './icon.component.scss'
})
export class IconComponent {
  readonly name = input.required<IconName>();
  readonly size = input(16);
  readonly stroke = input(1.75);
  protected readonly px = computed(() => Math.round(this.size() * UI_SCALE * 10) / 10);
  protected readonly paths = computed(() => ICON_PATHS[this.name()] ?? []);
}
