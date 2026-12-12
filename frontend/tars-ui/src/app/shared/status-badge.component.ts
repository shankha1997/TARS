import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span [class]="'pill ' + meta().tone" [class.live]="meta().live"><span class="dot"></span>{{ meta().label }}</span>`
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

@Component({
  selector: 'app-http-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `@if (status() !== null && status() !== undefined) {
    <span [class]="'pill ' + tone()" style="font-family:var(--mono)"><span class="dot"></span>HTTP {{ status() }}</span>
  }`
})
export class HttpBadgeComponent {
  readonly status = input<number | null | undefined>(null);
  protected readonly tone = computed(() => {
    const s = this.status() ?? 0;
    return s >= 200 && s < 300 ? 'success' : s >= 400 && s < 500 ? 'warning' : 'danger';
  });
}
