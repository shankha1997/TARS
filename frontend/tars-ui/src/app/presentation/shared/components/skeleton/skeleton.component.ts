import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-skeleton',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './skeleton.component.html',
  styleUrl: './skeleton.component.scss'
})
export class SkeletonComponent {
  readonly rows = input(4);
  readonly gap = input(18);
  protected readonly list = computed(() => Array.from({ length: this.rows() }, (_, i) => i));
}
