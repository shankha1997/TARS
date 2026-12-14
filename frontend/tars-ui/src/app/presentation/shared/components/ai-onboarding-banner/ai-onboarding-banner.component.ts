import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { QuotaTier } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { IconComponent } from '../icon/icon.component';

@Component({
  selector: 'app-ai-onboarding',
  imports: [FormsModule, RouterLink, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ai-onboarding-banner.component.html',
  styleUrl: './ai-onboarding-banner.component.scss'
})
export class AiOnboardingComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly status = inject(SetupStatusService);

  readonly inModal = input(false);
  readonly completed = output<void>();

  protected apiKey = '';
  protected quotaTier: QuotaTier = 'Free';
  protected defaultModel = 'gemini-3.8-flash';
  protected readonly showKey = signal(false);
  protected readonly busy = signal(false);
  protected readonly resultOk = signal(false);
  protected readonly resultMsg = signal<string | null>(null);

  protected async activate(): Promise<void> {
    const key = this.apiKey.trim();
    if (!key || this.busy()) return;
    this.busy.set(true);
    this.resultMsg.set(null);
    try {
      const check = await this.api.validateAiKey(key);
      if (!check.valid) {
        this.resultOk.set(false);
        this.resultMsg.set(check.message);
        return;
      }
      await this.api.saveAiSettings({
        apiKey: key,
        quotaTier: this.quotaTier,
        defaultModel: this.defaultModel
      });
      await this.api.validateAiKey(null);
      await this.status.refresh();
      this.resultOk.set(true);
      this.resultMsg.set(check.message);
      this.toast.success('Gemini API activated', check.message);
      this.apiKey = '';
      this.completed.emit();
    } catch (e) {
      this.resultOk.set(false);
      this.resultMsg.set(e instanceof Error ? e.message : 'Activation failed.');
    } finally {
      this.busy.set(false);
    }
  }
}
