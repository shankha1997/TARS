import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { statusMeta, triageMeta } from '../core/ticket-meta';

@Component({
  selector: 'app-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span [class]="'pill ' + meta().tone" [class.live]="meta().live"><span class="dot"></span>{{ meta().label }}</span>`
})
export class StatusBadgeComponent {
  readonly value = input<string | null | undefined>(null);
  /** 'status' for ticket status, 'triage' for triage/action type. */
  readonly kind = input<'status' | 'triage'>('status');
  protected readonly meta = computed(() => this.kind() === 'status' ? statusMeta(this.value()) : triageMeta(this.value()));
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
