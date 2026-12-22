import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { VoiceSettings } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { AtomAgentComponent } from '../../../shared/components/atom-agent/atom-agent.component';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';

type KeyStation = 'gemini' | 'voice';
type Station = KeyStation | 'supabase';
interface CheckResult {
  valid: boolean;
  message: string;
}

/** Paste, check and save the three keys (spec open-source-voice-agent.md). A key is saved only after the provider accepts it. */
@Component({
  selector: 'app-setup-page',
  imports: [FormsModule, RouterLink, AtomAgentComponent, ClayArtComponent, IconComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './setup-page.component.html',
  styleUrl: './setup-page.component.scss'
})
export class SetupPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  protected readonly status = inject(SetupStatusService);

  protected readonly loading = signal(true);
  protected readonly busy = signal<Station | null>(null);
  protected readonly voice = signal<VoiceSettings | null>(null);
  protected readonly results = signal<Partial<Record<Station, CheckResult>>>({});
  protected readonly shown = signal<Partial<Record<Station, boolean>>>({});

  protected readonly supabase = { projectUrl: '', secretKey: '', connectionString: '' };
  protected readonly keys: Record<KeyStation, string> = { gemini: '', voice: '' };

  protected readonly stations = computed(() => {
    const ai = this.status.aiSettings();
    const voice = this.voice();
    return [
      {
        id: 'gemini' as const,
        number: 2,
        name: 'Gemini',
        role: 'Thinks and writes the answer',
        art: 'gemini' as const,
        placeholder: 'AIza…',
        help: 'Create one in Google AI Studio.',
        link: 'https://aistudio.google.com/apikey',
        saved: !!ai?.hasApiKey,
        last4: ai?.apiKeyLast4 ?? null,
        ready: !!ai?.hasApiKey && !!ai.isValidated
      },
      {
        id: 'voice' as const,
        number: 3,
        name: 'ElevenLabs',
        role: 'Reads the answer aloud',
        art: 'voice' as const,
        placeholder: 'sk_…',
        help: 'The key needs Text to Speech access.',
        link: 'https://elevenlabs.io/app/settings/api-keys',
        saved: !!voice?.hasApiKey,
        last4: voice?.apiKeyLast4 ?? null,
        ready: !!voice?.hasApiKey && !!voice.isValidated
      }
    ];
  });
  protected readonly connected = computed(() => !!this.status.supabase()?.connected);
  protected readonly readyCount = computed(() => (this.connected() ? 1 : 0) + this.stations().filter(s => s.ready).length);

  constructor() {
    usePage({ section: 'Workspace', title: 'Setup' });
    void this.reload().finally(() => this.loading.set(false));
  }

  private async reload(): Promise<void> {
    await this.status.refresh();
    if (!this.connected()) {
      this.voice.set(null);
      return;
    }
    try {
      this.voice.set(await this.api.voiceSettings());
    } catch (e) {
      this.toast.error('Could not load voice settings', e);
    }
  }

  protected toggle(id: Station): void {
    this.shown.update(s => ({ ...s, [id]: !s[id] }));
  }

  protected supabaseFilled(): boolean {
    const s = this.supabase;
    return !!(s.projectUrl.trim() && s.secretKey.trim() && s.connectionString.trim());
  }

  protected connectSupabase(): Promise<void> {
    return this.run('supabase', async () => {
      const result = await this.api.connectSupabase({
        projectUrl: this.supabase.projectUrl.trim(),
        secretKey: this.supabase.secretKey.trim(),
        connectionString: this.supabase.connectionString.trim()
      });
      if (result.valid) Object.assign(this.supabase, { projectUrl: '', secretKey: '', connectionString: '' });
      return result;
    });
  }

  protected testSupabase(): Promise<void> {
    return this.run('supabase', () => this.api.validateSupabase());
  }

  protected async disconnectSupabase(): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Disconnect Supabase?',
      message: 'TARS forgets the saved connection. Your projects and documents stay in Supabase.',
      confirmLabel: 'Disconnect',
      danger: true
    });
    if (!ok) return;
    this.busy.set('supabase');
    try {
      await this.api.disconnectSupabase();
      this.results.set({});
      await this.reload();
    } catch (e) {
      this.toast.error('Could not disconnect Supabase', e);
    } finally {
      this.busy.set(null);
    }
  }

  protected connectKey(id: KeyStation): Promise<void> {
    return this.run(id, async () => {
      const validate = (key: string | null) => (id === 'gemini' ? this.api.validateAiKey(key) : this.api.validateVoiceKey(key));
      const entered = this.keys[id].trim();
      if (entered) {
        const check = await validate(entered);
        if (!check.valid) return check;
        if (id === 'gemini') await this.api.saveAiSettings({ apiKey: entered });
        else await this.api.saveVoiceSettings({ apiKey: entered });
        this.keys[id] = '';
      }
      return validate(null);
    });
  }

  private async run(id: Station, check: () => Promise<CheckResult>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(id);
    this.results.update(r => ({ ...r, [id]: undefined }));
    try {
      const result = await check();
      this.results.update(r => ({ ...r, [id]: result }));
      if (result.valid) await this.reload();
    } catch (e) {
      this.results.update(r => ({ ...r, [id]: { valid: false, message: e instanceof Error ? e.message : 'The check could not be completed.' } }));
    } finally {
      this.busy.set(null);
    }
  }
}
