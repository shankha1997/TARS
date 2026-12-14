import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './status-badge.component.html',
  styleUrl: './status-badge.component.scss'
})
export class StatusBadgeComponent {
  readonly active = input<boolean>(true);
  readonly label = input<string | null>(null);
  readonly tone = input<'success' | 'warning' | 'danger' | 'info' | 'accent' | 'indigo' | null>(null);
  readonly live = input(false);

  protected readonly meta = computed(() => {
    const t = this.tone() ?? (this.active() ? 'success' : 'neutral');
    const l = this.label() ?? (this.active() ? 'Active' : 'Inactive');
    return { tone: t, label: l, live: this.live() };
  });
}
