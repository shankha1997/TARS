import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/theme.service';
import { ConfirmDialogComponent } from './shared/modal.component';
import { ToastStackComponent } from './shared/toast-stack.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastStackComponent, ConfirmDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<router-outlet /><app-toast-stack /><app-confirm-dialog />`
})
export class App {
  /** Created here so the saved theme applies on every page, including /dev-verify. */
  private readonly theme = inject(ThemeService);
}
