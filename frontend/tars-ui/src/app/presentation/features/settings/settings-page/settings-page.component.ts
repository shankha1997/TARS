import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { errorMessage } from '../../../../core/interceptors/http-error.interceptor';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  AiKeyValidationResult,
  AiSettings,
  ModelTierLimits,
  Project,
  QuotaTier,
  UsageSummary,
  VectorSettings,
  VectorVerifyResult
} from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';
import { VoiceKeyCardComponent } from '../voice-key-card/voice-key-card.component';

@Component({
  selector: 'app-settings-page',
  imports: [ClayArtComponent, FormsModule, RouterLink, IconComponent, SkeletonComponent, TimeAgoPipe, VoiceKeyCardComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './settings-page.component.html',
  styleUrl: './settings-page.component.scss'
})
export class SettingsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  protected readonly status = inject(SetupStatusService);

  protected readonly loading = signal(true);
  protected readonly settings = signal<AiSettings | null>(null);
  protected readonly usage = signal<UsageSummary | null>(null);
  protected readonly projects = signal<Project[]>([]);
  protected readonly validation = signal<AiKeyValidationResult | null>(null);
  protected readonly vectorSettings = signal<VectorSettings | null>(null);

  protected readonly showKey = signal(false);
  protected readonly savingKey = signal(false);
  protected readonly savingProfiles = signal(false);
  protected readonly syncingVectors = signal(false);
  protected readonly verifyingVector = signal(false);
  protected readonly vectorVerify = signal<VectorVerifyResult | null>(null);
  protected readonly vectorSyncError = signal<string | null>(null);

  protected apiKeyInput = '';
  protected vectorEnabled = true;
  protected defaultModel = 'gemini-3.8-flash';
  protected defaultMode = 'Balanced';
  protected embeddingModel = 'gemini-embedding-001';
  protected quotaTier: QuotaTier = 'Free';
  protected editableLimits: Record<string, ModelTierLimits> = {};
  protected usageProjectId: number | null = null;
  protected usageDays = 7;

  protected readonly chatModels = computed(() => (this.settings()?.availableModels ?? []).filter(m => !m.isEmbedding));
  protected readonly editableModels = computed(() => this.settings()?.availableModels ?? []);
  protected readonly maxDailyTokens = computed(() => {
    const rows = this.usage()?.dailySeries ?? [];
    return Math.max(1, ...rows.map(r => r.tokens));
  });

  protected readonly chartBars = computed(() => {
    const rows = this.usage()?.dailySeries ?? [];
    if (rows.length === 0) return [];
    const maxTok = this.maxDailyTokens();
    const plotW = 720;
    const slotCount = Math.max(rows.length, 7);
    const slotW = plotW / slotCount;
    const barW = Math.min(36, Math.max(14, slotW * 0.42));
    return rows.map((r, i) => {
      const h = Math.max(6, Math.round((r.tokens / maxTok) * 84));
      const x = Math.round(20 + i * slotW + (slotW - barW) / 2);
      const y = 114 - h;
      return { date: r.date, shortDate: r.date.slice(5), tokens: r.tokens, requests: r.requests, x, y, w: Math.round(barW), h };
    });
  });

  constructor() {
    usePage({ section: 'System', title: 'AI Settings & Usage' });
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const [s, u, p, vs] = await Promise.all([
        this.api.aiSettings(),
        this.api.usageSummary(this.usageProjectId, this.usageDays),
        this.api.projects(),
        this.api.vectorSettings()
      ]);
      this.applySettings(s);
      this.applyVectorSettings(vs);
      this.usage.set(u);
      this.projects.set(p);
    } catch (e) {
      this.toast.error('Could not load AI settings', e);
    } finally {
      this.loading.set(false);
    }
  }

  private applyVectorSettings(vs: VectorSettings): void {
    this.vectorSettings.set(vs);
    this.vectorEnabled = vs.enabled;
  }

  private applySettings(s: AiSettings): void {
    this.settings.set(s);
    this.defaultModel = s.defaultModel;
    this.defaultMode = s.defaultAnalysisMode;
    this.embeddingModel = s.embeddingModel;
    this.quotaTier = (s.quotaTier as QuotaTier) || 'Free';
    const nextLimits: Record<string, ModelTierLimits> = {};
    for (const m of s.availableModels) {
      nextLimits[m.modelId] = { ...m.effectiveLimits };
    }
    this.editableLimits = nextLimits;
  }

  protected limitOf(modelId: string, field: keyof ModelTierLimits): number {
    return this.editableLimits[modelId]?.[field] ?? 0;
  }

  protected setLimit(modelId: string, field: keyof ModelTierLimits, val: number): void {
    const cur = this.editableLimits[modelId] ?? { rpm: 10, rpd: 250, tpm: 250000 };
    this.editableLimits[modelId] = { ...cur, [field]: Math.max(0, Number(val) || 0) };
  }

  protected async saveAndValidate(): Promise<void> {
    if (this.savingKey()) return;
    this.savingKey.set(true);
    try {
      const entered = this.apiKeyInput.trim();
      if (entered) {
        const check = await this.api.validateAiKey(entered);
        this.validation.set(check);
        if (!check.valid) {
          this.toast.error('Invalid Gemini API key', check.message);
          return;
        }
        await this.api.saveAiSettings({ apiKey: entered });
        this.apiKeyInput = '';
      }
      const savedCheck = await this.api.validateAiKey(null);
      this.validation.set(savedCheck);
      const updated = await this.api.aiSettings();
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      if (savedCheck.valid) this.toast.success('Gemini API validated', savedCheck.message);
      else this.toast.error('Gemini API check failed', savedCheck.message);
    } catch (e) {
      this.toast.error('Could not validate key', e);
    } finally {
      this.savingKey.set(false);
    }
  }

  protected async clearKey(): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Clear stored Gemini API key?',
      message: 'TARS will switch to local deterministic Mock mode until a new API key is configured.',
      confirmLabel: 'Clear Key',
      danger: true
    });
    if (!ok) return;
    this.savingKey.set(true);
    try {
      const updated = await this.api.saveAiSettings({ clearApiKey: true });
      this.applySettings(updated);
      this.validation.set(null);
      await this.status.refresh();
      this.toast.info('API key cleared', 'Mock fallback mode active.');
    } catch (e) {
      this.toast.error('Could not clear key', e);
    } finally {
      this.savingKey.set(false);
    }
  }

  protected async onTierChanged(tier: QuotaTier): Promise<void> {
    this.quotaTier = tier;
    if (tier !== 'Custom') {
      await this.saveProfiles(false);
    }
  }

  protected async saveProfiles(clearCustomLimits = false): Promise<void> {
    if (this.savingProfiles()) return;
    this.savingProfiles.set(true);
    try {
      const updated = await this.api.saveAiSettings({
        defaultModel: this.defaultModel,
        defaultAnalysisMode: this.defaultMode,
        embeddingModel: this.embeddingModel,
        quotaTier: this.quotaTier,
        modelLimits: this.quotaTier === 'Custom' ? this.editableLimits : clearCustomLimits ? {} : undefined
      });
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      this.toast.success('AI profile saved');
    } catch (e) {
      this.toast.error('Could not save profile', e);
    } finally {
      this.savingProfiles.set(false);
    }
  }

  protected async saveLimits(): Promise<void> {
    if (this.savingProfiles()) return;
    this.savingProfiles.set(true);
    try {
      this.quotaTier = 'Custom';
      const updated = await this.api.saveAiSettings({
        quotaTier: 'Custom',
        modelLimits: this.editableLimits
      });
      this.applySettings(updated);
      await Promise.all([this.status.refresh(), this.reloadUsage()]);
      this.toast.success('Custom model limits saved');
    } catch (e) {
      this.toast.error('Could not save limits', e);
    } finally {
      this.savingProfiles.set(false);
    }
  }

  protected async reloadUsage(): Promise<void> {
    try {
      this.usage.set(await this.api.usageSummary(this.usageProjectId, this.usageDays));
    } catch (e) {
      this.toast.error('Could not load usage telemetry', e);
    }
  }

  protected async verifyVector(): Promise<void> {
    if (this.verifyingVector()) return;
    this.verifyingVector.set(true);
    this.vectorSyncError.set(null);
    try {
      const res = await this.api.verifyVectorConnection();
      this.vectorVerify.set(res);
      const updatedSettings = await this.api.vectorSettings();
      this.applyVectorSettings(updatedSettings);
      await this.status.refresh();
      if (res.connected && res.collectionExists) this.toast.success('Supabase pgvector verified', res.message || 'Connected');
      else this.toast.error(res.errorCategory || 'pgvector check failed', res.message);
    } catch (e) {
      this.toast.error('pgvector verification failed', e);
    } finally {
      this.verifyingVector.set(false);
    }
  }

  protected async syncAllVectors(): Promise<void> {
    if (this.syncingVectors()) return;
    this.syncingVectors.set(true);
    this.vectorSyncError.set(null);
    try {
      const res = await this.api.syncAllVectors();
      this.toast.success('All chunks synced to pgvector', `${res.syncedChunks} synced · ${res.totalPoints} total vectors`);
      await this.status.refresh();
    } catch (e) {
      this.vectorSyncError.set(errorMessage(e));
      this.toast.error('pgvector sync failed', e);
    } finally {
      this.syncingVectors.set(false);
    }
  }
}
