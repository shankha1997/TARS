import { Injectable, computed, inject, signal } from '@angular/core';
import { AiSettings, DashboardSummary } from '../../domain/models';
import { ApiService } from '../../infrastructure/api/api.service';

/** Live platform status, setup progress, and first-run Gemini onboarding gate. */
@Injectable({ providedIn: 'root' })
export class SetupStatusService {
  private readonly api = inject(ApiService);
  readonly summary = signal<DashboardSummary | null>(null);
  readonly aiSettings = signal<AiSettings | null>(null);
  readonly offline = signal(false);
  readonly onboardingModalOpen = signal(false);
  readonly bannerDismissed = signal(false);

  readonly needsKeyOnboarding = computed(() => {
    const s = this.summary();
    if (!s) return false;
    return !s.ai.hasApiKey || !s.ai.isValidated;
  });

  readonly voiceEnabled = computed(() => !!this.summary()?.ai.voiceEnabled);

  readonly showOnboardingBanner = computed(
    () => !this.offline() && this.needsKeyOnboarding() && !this.bannerDismissed()
  );

  readonly steps = computed(() => {
    const s = this.summary();
    return [
      { key: 'ai', label: 'Connect Gemini key', done: !!(s?.ai.hasApiKey && s?.ai.isValidated), link: '/settings' },
      { key: 'projects', label: 'Create chatbot project', done: (s?.projects ?? 0) > 0, link: '/projects' },
      { key: 'docs', label: 'Upload SOP / BRD docs', done: (s?.chunks ?? 0) > 0, link: '/knowledge' }
    ];
  });

  readonly completed = computed(() => this.steps().filter(s => s.done).length);
  readonly setupDone = computed(() => this.completed() === this.steps().length);

  openOnboarding(): void {
    this.onboardingModalOpen.set(true);
  }

  closeOnboarding(): void {
    this.onboardingModalOpen.set(false);
  }

  dismissBanner(): void {
    this.bannerDismissed.set(true);
  }

  async refresh(): Promise<void> {
    try {
      const [sum, ai] = await Promise.all([this.api.summary(), this.api.aiSettings()]);
      this.summary.set(sum);
      this.aiSettings.set(ai);
      this.offline.set(false);
    } catch {
      this.offline.set(true);
    }
  }
}
