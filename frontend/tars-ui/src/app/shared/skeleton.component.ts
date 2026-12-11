import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-skeleton',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stack" [style.gap.px]="gap()" style="padding:16px 18px" aria-busy="true" aria-label="Loading">
      @for (r of list(); track r) {
        <div class="row" style="gap:12px">
          <div class="skeleton" style="width:32px;height:32px;border-radius:8px;flex:none"></div>
          <div class="stack grow" style="gap:6px">
            <div class="skeleton" [style.width.%]="60 - (r % 3) * 12" style="height:11px"></div>
            <div class="skeleton" [style.width.%]="38 + (r % 2) * 14" style="height:9px"></div>
          </div>
        </div>
      }
    </div>
  `
})
export class SkeletonComponent {
  readonly rows = input(4);
  readonly gap = input(18);
  protected readonly list = computed(() => Array.from({ length: this.rows() }, (_, i) => i));
}
