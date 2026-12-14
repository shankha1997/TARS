import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-http-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './http-badge.component.html',
  styleUrl: './http-badge.component.scss'
})
export class HttpBadgeComponent {
  readonly status = input<number | null | undefined>(null);

  protected readonly tone = computed(() => {
    const s = this.status() ?? 0;
    return s >= 200 && s < 300 ? 'success' : s >= 400 && s < 500 ? 'warning' : 'danger';
  });
}
