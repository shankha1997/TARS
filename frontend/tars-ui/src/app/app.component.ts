import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/services/theme.service';
import { ConfirmDialogComponent } from './presentation/shared/components/confirm-dialog/confirm-dialog.component';
import { ToastStackComponent } from './presentation/shared/components/toast-stack/toast-stack.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ToastStackComponent, ConfirmDialogComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss'
})
export class AppComponent {
  private readonly theme = inject(ThemeService);
  protected readonly clay = ['blue', 'red', 'yellow', 'green', 'plain'];
}

export { AppComponent as App };
