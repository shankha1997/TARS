import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { ToastService } from '../../../../core/services/toast.service';
import { IconComponent } from '../icon/icon.component';

/** Dark terminal card for API integration snippets with one-click copy. */
@Component({
  selector: 'app-snippet-viewer',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './snippet-viewer.component.html',
  styleUrl: './snippet-viewer.component.scss'
})
export class SnippetViewerComponent {
  private readonly toast = inject(ToastService);
  readonly code = input.required<string>();
  readonly label = input('bash');
  protected readonly copied = signal(false);

  protected async copy(text: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(true);
      this.toast.success('Snippet copied to clipboard');
      setTimeout(() => this.copied.set(false), 1800);
    } catch {
      this.toast.error('Could not access the clipboard');
    }
  }
}
