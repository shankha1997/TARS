import { Injectable, computed, inject, signal } from '@angular/core';
import { AiSettings, DashboardSummary, SupabaseSettings } from '../../domain/models';
import { ApiService } from '../../infrastructure/api/api.service';

/** Live platform status and setup progress. */
@Injectable({ providedIn: 'root' })
export class SetupStatusService {
  private readonly api = inject(ApiService);
  readonly summary = signal<DashboardSummary | null>(null);
  readonly aiSettings = signal<AiSettings | null>(null);
  readonly supabase = signal<SupabaseSettings | null>(null);
  readonly offline = signal(false);

  readonly needsSupabase = computed(() => this.supabase()?.connected === false);
  readonly needsKeys = computed(() => {
    const s = this.summary();
    return this.needsSupabase() || (!!s && (!s.ai.hasApiKey || !s.ai.isValidated));
  });

  readonly voiceEnabled = computed(() => !!this.summary()?.ai.voiceEnabled);

  readonly steps = computed(() => {
    const s = this.summary();
    return [
      { key: 'supabase', label: 'Connect Supabase', done: !!this.supabase()?.connected, link: '/setup' },
      { key: 'ai', label: 'Connect Gemini', done: !!(s?.ai.hasApiKey && s?.ai.isValidated), link: '/setup' },
      { key: 'voice', label: 'Connect ElevenLabs', done: this.voiceEnabled(), link: '/setup' },
      { key: 'projects', label: 'Create a project', done: (s?.projects ?? 0) > 0, link: '/projects' },
      { key: 'docs', label: 'Upload documents', done: (s?.chunks ?? 0) > 0, link: '/knowledge' }
    ];
  });

  readonly completed = computed(() => this.steps().filter(s => s.done).length);
  readonly setupDone = computed(() => this.completed() === this.steps().length);

  async refresh(): Promise<void> {
    try {
      // Answers without a database, so a missing connection is not mistaken for an unreachable API.
      const supabase = await this.api.supabaseSettings();
      this.supabase.set(supabase);
      if (!supabase.connected) {
        this.summary.set(null);
        this.aiSettings.set(null);
        this.offline.set(false);
        return;
      }
      const [sum, ai] = await Promise.all([this.api.summary(), this.api.aiSettings()]);
      this.summary.set(sum);
      this.aiSettings.set(ai);
      this.offline.set(false);
    } catch {
      this.offline.set(true);
    }
  }
}
