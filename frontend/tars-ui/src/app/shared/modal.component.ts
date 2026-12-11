import { ChangeDetectionStrategy, Component, inject, input, output } from '@angular/core';
import { ConfirmService } from '../core/confirm.service';

@Component({
  selector: 'app-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'open() && closed.emit()' },
  template: `
    <div class="overlay-backdrop modal-backdrop" [class.open]="open()" (click)="closed.emit()"></div>
    <section class="modal" [class.open]="open()" [style.--modal-w]="width() + 'px'" role="dialog" aria-modal="true" [attr.aria-hidden]="!open()">
      <header class="modal-header">
        <h2>{{ title() }}</h2>
        @if (subtitle()) { <p class="small muted" style="margin-top:2px">{{ subtitle() }}</p> }
      </header>
      <div class="modal-body"><ng-content /></div>
      <footer class="modal-footer"><ng-content select="[modal-footer]" /></footer>
    </section>
  `
})
export class ModalComponent {
  readonly open = input(false);
  readonly title = input('');
  readonly subtitle = input<string | null>(null);
  readonly width = input(480);
  readonly closed = output<void>();
}

/** Single confirmation dialog driven by ConfirmService (mounted in the app root). */
@Component({
  selector: 'app-confirm-dialog',
  imports: [ModalComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-modal [open]="!!confirm.pending()" [title]="confirm.pending()?.title ?? ''" [width]="440" (closed)="confirm.answer(false)">
      <p style="line-height:1.6">{{ confirm.pending()?.message }}</p>
      <ng-container modal-footer>
        <button class="btn btn-secondary" (click)="confirm.answer(false)">Cancel</button>
        <button class="btn" [class.btn-danger-solid]="confirm.pending()?.danger" [class.btn-primary]="!confirm.pending()?.danger" (click)="confirm.answer(true)">
          {{ confirm.pending()?.confirmLabel ?? 'Confirm' }}
        </button>
      </ng-container>
    </app-modal>
  `
})
export class ConfirmDialogComponent {
  protected readonly confirm = inject(ConfirmService);
}
