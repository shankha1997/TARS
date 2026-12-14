import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { ModalComponent } from '../modal/modal.component';

/** Single confirmation dialog driven by ConfirmService (mounted in the app root). */
@Component({
  selector: 'app-confirm-dialog',
  imports: [ModalComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './confirm-dialog.component.html',
  styleUrl: './confirm-dialog.component.scss'
})
export class ConfirmDialogComponent {
  protected readonly confirm = inject(ConfirmService);
}
