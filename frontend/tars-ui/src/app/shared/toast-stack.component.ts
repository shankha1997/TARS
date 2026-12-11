import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ToastService } from '../core/toast.service';
import { IconComponent } from './icon.component';

@Component({
  selector: 'app-toast-stack',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="toast-stack" aria-live="polite">
      @for (t of toast.toasts(); track t.id) {
        <div class="toast" [class]="'toast ' + t.kind" role="status">
          <app-icon class="toast-icon" [name]="t.kind === 'success' ? 'checkCircle' : t.kind === 'error' ? 'xCircle' : 'info'" />
          <div class="grow">
            <div class="toast-title">{{ t.title }}</div>
            @if (t.message) { <div class="toast-msg">{{ t.message }}</div> }
          </div>
          <button class="btn btn-ghost btn-icon btn-sm" (click)="toast.dismiss(t.id)" aria-label="Dismiss"><app-icon name="x" [size]="14" /></button>
        </div>
      }
    </div>
  `
})
export class ToastStackComponent {
  protected readonly toast = inject(ToastService);
}
