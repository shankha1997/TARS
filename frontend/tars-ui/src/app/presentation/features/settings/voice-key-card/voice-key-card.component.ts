import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { VoiceKeyValidationResult, VoiceSettings } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';

/** ElevenLabs key manager for answer narration (spec answer-narration.md AC-8). */
@Component({
  selector: 'app-voice-key-card',
  imports: [FormsModule, IconComponent, SkeletonComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './voice-key-card.component.html',
  styleUrl: './voice-key-card.component.scss'
})
export class VoiceKeyCardComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly status = inject(SetupStatusService);

  protected readonly loading = signal(true);
  protected readonly settings = signal<VoiceSettings | null>(null);
  protected readonly validation = signal<VoiceKeyValidationResult | null>(null);
  protected readonly showKey = signal(false);
  protected readonly busy = signal(false);
  protected keyInput = '';

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.settings.set(await this.api.voiceSettings());
    } catch (e) {
      this.toast.error('Could not load voice settings', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected async saveAndValidate(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const entered = this.keyInput.trim();
      if (entered) {
        // Check before saving so a typo never replaces a working key.
        const check = await this.api.validateVoiceKey(entered);
        this.validation.set(check);
        if (!check.valid) {
          this.toast.error('ElevenLabs rejected the key', check.message);
          return;
        }
        await this.api.saveVoiceSettings({ apiKey: entered });
        this.keyInput = '';
      }
      const result = await this.api.validateVoiceKey(null);
      this.validation.set(result);
      this.settings.set(await this.api.voiceSettings());
      await this.status.refresh();
      if (result.valid) this.toast.success(entered ? 'ElevenLabs key saved' : 'Voice connection verified', result.message);
      else this.toast.error('ElevenLabs check failed', result.message);
    } catch (e) {
      this.toast.error('Could not save the ElevenLabs key', e);
    } finally {
      this.busy.set(false);
    }
  }

  protected async clearKey(): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Clear the saved ElevenLabs key?',
      message: 'TARS falls back to ELEVENLABS_API_KEY in .env if it is set; otherwise the Listen button is hidden.',
      confirmLabel: 'Clear Key',
      danger: true
    });
    if (!ok) return;
    this.busy.set(true);
    try {
      this.settings.set(await this.api.saveVoiceSettings({ clearApiKey: true }));
      this.validation.set(null);
      await this.status.refresh();
      this.toast.info('ElevenLabs key cleared', this.settings()?.hasApiKey ? 'Using the key from .env.' : 'Listen is now hidden.');
    } catch (e) {
      this.toast.error('Could not clear the key', e);
    } finally {
      this.busy.set(false);
    }
  }
}
