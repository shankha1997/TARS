import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { ToastService } from '../../../../core/services/toast.service';
import { BrdUpload } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { FullDatePipe, TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';

@Component({
  selector: 'app-brd-upload-history',
  imports: [EmptyStateComponent, IconComponent, SkeletonComponent, TimeAgoPipe, FullDatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './brd-upload-history.component.html',
  styleUrl: './brd-upload-history.component.scss'
})
export class BrdUploadHistoryComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  readonly projectId = input.required<number>();
  readonly refresh = input(0);

  protected readonly rows = signal<BrdUpload[]>([]);
  protected readonly loading = signal(true);

  constructor() {
    effect(() => {
      const projectId = this.projectId();
      this.refresh();
      void this.load(projectId);
    });
  }

  private async load(projectId: number): Promise<void> {
    this.loading.set(true);
    try {
      this.rows.set(await this.api.brdUploads(projectId));
    } catch (e) {
      this.toast.error('Could not load upload history', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected size(b: number): string {
    return b < 1024 ? `${b} B` : b < 1024 * 1024 ? `${(b / 1024).toFixed(0)} KB` : `${(b / (1024 * 1024)).toFixed(1)} MB`;
  }
}
