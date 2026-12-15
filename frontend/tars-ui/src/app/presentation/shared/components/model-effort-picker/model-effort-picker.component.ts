import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, output, signal } from '@angular/core';
import { AnalysisMode, AnalysisModeInfo, AvailableModel, ModelQuotaStatus } from '../../../../domain/models';
import { IconComponent } from '../icon/icon.component';

export interface EffortOption {
  mode: AnalysisMode;
  label: string;
  shortDesc: string;
  defaultTopK: number;
  defaultVisuals: number;
}

export const EFFORT_OPTIONS: readonly EffortOption[] = [
  { mode: 'Fast', label: 'Fast', shortDesc: 'Quick lookup & concise SOP steps', defaultTopK: 6, defaultVisuals: 4 },
  { mode: 'Balanced', label: 'Balanced', shortDesc: 'Default multi-doc synthesis & visual pairing', defaultTopK: 8, defaultVisuals: 6 },
  { mode: 'Deep', label: 'Deep', shortDesc: 'Exhaustive cross-section synthesis', defaultTopK: 12, defaultVisuals: 8 },
  { mode: 'StrictVisual', label: 'Precision', shortDesc: 'Max strictness & visual verification', defaultTopK: 14, defaultVisuals: 8 }
];

const FALLBACK_MODEL_DEFS: readonly { modelId: string; displayName: string; tierSummary: string; description: string }[] = [
  {
    modelId: 'gemini-3.5-flash-lite',
    displayName: 'Gemini 3.5 Flash-Lite',
    tierSummary: 'Fast · High Quota',
    description: 'Ultra-low latency for direct Q&A and concise SOP steps.'
  },
  {
    modelId: 'gemini-3.8-flash',
    displayName: 'Gemini 3.8 Flash',
    tierSummary: 'Balanced · Recommended',
    description: 'Fast multi-document synthesis with numbered steps and image pairing.'
  },
  {
    modelId: 'gemini-3.6-flash',
    displayName: 'Gemini 3.6 Flash',
    tierSummary: 'Balanced · Fallback',
    description: 'Reliable fast flash fallback for steady grounding.'
  },
  {
    modelId: 'gemini-4-hydrogen',
    displayName: 'Gemini 4 Hydrogen',
    tierSummary: 'Deep Analysis',
    description: 'Advanced reasoning across intricate BRDs and cross-section workflows.'
  },
  {
    modelId: 'gemini-4-neon',
    displayName: 'Gemini 4 Neon',
    tierSummary: 'Frontier · Precision',
    description: 'High-precision synthesis for strict verification and complex visual SOPs.'
  },
  {
    modelId: 'gemini-4-carbon',
    displayName: 'Gemini 4 Carbon',
    tierSummary: 'Frontier · Deep Audit',
    description: 'Maximum-depth precision model for multi-module compliance.'
  }
];

/** Server picks Lite / Flash / Pro per question (see AutoModelRouter). */
export const AUTO_MODEL_ID = 'auto';

const AUTO_ITEM: PickerModelItem = {
  modelId: AUTO_MODEL_ID,
  displayName: 'Auto',
  tierSummary: 'Saves quota · Pro when needed',
  description: 'Picks the lightest model that can answer well; escalates to a pro model for hard questions.',
  discoveredLive: false
};

export function normalizeAnalysisMode(raw: string | null | undefined): AnalysisMode | null {
  const m = raw?.trim().toLowerCase();
  if (!m) return null;
  if (m === 'fast') return 'Fast';
  if (m === 'balanced') return 'Balanced';
  if (m === 'deep') return 'Deep';
  if (m === 'strictvisual' || m === 'precision' || m === 'strict') return 'StrictVisual';
  return null;
}

export interface PickerModelItem {
  modelId: string;
  displayName: string;
  tierSummary: string;
  description: string;
  discoveredLive: boolean;
}

@Component({
  selector: 'app-model-effort-picker',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(document:click)': 'onDocumentClick($event)',
    '(document:keydown.escape)': 'close()'
  },
  templateUrl: './model-effort-picker.component.html',
  styleUrl: './model-effort-picker.component.scss'
})
export class ModelEffortPickerComponent {
  private readonly hostRef = inject(ElementRef<HTMLElement>);

  readonly models = input<AvailableModel[]>([]);
  readonly quotas = input<ModelQuotaStatus[]>([]);
  readonly analysisModes = input<AnalysisModeInfo[]>([]);
  readonly selectedModel = input.required<string>();
  readonly analysisMode = input.required<AnalysisMode>();
  readonly disabled = input(false);

  readonly selectedModelChange = output<string>();
  readonly analysisModeChange = output<AnalysisMode>();

  protected readonly open = signal(false);
  protected readonly effortOptions = EFFORT_OPTIONS;

  protected readonly resolvedModels = computed<PickerModelItem[]>(() => {
    const incoming = this.models().filter(m => !m.isEmbedding);
    const items: PickerModelItem[] =
      incoming.length > 0
        ? incoming.map(m => ({
            modelId: m.modelId,
            displayName: m.displayName || m.modelId,
            tierSummary: m.tierSummary,
            description: m.description,
            discoveredLive: m.discoveredLive
          }))
        : this.buildFallbackModels();
    items.unshift(AUTO_ITEM);

    const activeId = this.selectedModel().trim();
    if (activeId && !items.some(m => m.modelId.toLowerCase() === activeId.toLowerCase())) {
      const knownFallback = FALLBACK_MODEL_DEFS.find(f => f.modelId.toLowerCase() === activeId.toLowerCase());
      items.unshift({
        modelId: activeId,
        displayName: knownFallback?.displayName ?? activeId,
        tierSummary: knownFallback?.tierSummary ?? 'Active Selection',
        description: knownFallback?.description ?? 'Selected model override.',
        discoveredLive: false
      });
    }
    return items;
  });

  protected readonly activeModelItem = computed(() => {
    const id = this.selectedModel().toLowerCase();
    return this.resolvedModels().find(m => m.modelId.toLowerCase() === id) ?? null;
  });

  protected readonly activeModelLabel = computed(
    () => this.activeModelItem()?.displayName || this.selectedModel() || 'Select model'
  );

  protected readonly activeEffortOption = computed(
    () => EFFORT_OPTIONS.find(o => o.mode === this.analysisMode()) ?? EFFORT_OPTIONS[1]
  );

  protected readonly activeEffortLabel = computed(() => this.activeEffortOption().label);

  /** Under Auto the server picks the effort per question, so the effort choice is turned off. */
  protected readonly isAuto = computed(() => this.selectedModel().trim().toLowerCase() === AUTO_MODEL_ID);

  protected readonly activeEffortMeta = computed(() => {
    if (this.isAuto()) return 'Auto';
    const opt = this.activeEffortOption();
    const live = this.analysisModes().find(m => normalizeAnalysisMode(m.mode) === opt.mode);
    const topK = live?.topK ?? opt.defaultTopK;
    const visuals = live?.maxVisuals ?? opt.defaultVisuals;
    return `TopK ${topK} · ${visuals} visuals`;
  });

  protected readonly activeEffortDesc = computed(() =>
    this.isAuto() ? 'Auto picks effort per question: Fast, Balanced or Deep' : this.activeEffortOption().shortDesc
  );

  protected readonly triggerTooltip = computed(() =>
    this.isAuto()
      ? 'Model: Auto · Effort: picked per question'
      : `Model: ${this.activeModelLabel()} · Effort: ${this.activeEffortLabel()} (${this.activeEffortMeta()})`
  );

  protected toggle(event: Event): void {
    event.stopPropagation();
    if (this.disabled()) return;
    this.open.update(v => !v);
  }

  protected close(): void {
    if (this.open()) this.open.set(false);
  }

  protected onDocumentClick(event: Event): void {
    if (!this.open()) return;
    const target = event.target as Node | null;
    if (target && !this.hostRef.nativeElement.contains(target)) {
      this.open.set(false);
    }
  }

  protected pickModel(modelId: string): void {
    this.selectedModelChange.emit(modelId);
    this.open.set(false);
  }

  protected pickEffort(mode: AnalysisMode): void {
    if (this.isAuto()) return;
    this.analysisModeChange.emit(mode);
  }

  protected isModelActive(modelId: string): boolean {
    return this.selectedModel().toLowerCase() === modelId.toLowerCase();
  }

  protected quotaOf(modelId: string): ModelQuotaStatus | null {
    const id = modelId.toLowerCase();
    return this.quotas().find(q => q.modelId.toLowerCase() === id) ?? null;
  }

  private buildFallbackModels(): PickerModelItem[] {
    const quotaModels = this.quotas().filter(q => !q.isEmbedding);
    if (quotaModels.length > 0) {
      return quotaModels.map(q => {
        const known = FALLBACK_MODEL_DEFS.find(f => f.modelId.toLowerCase() === q.modelId.toLowerCase());
        return {
          modelId: q.modelId,
          displayName: q.displayName || known?.displayName || q.modelId,
          tierSummary: known?.tierSummary ?? q.analysisMode,
          description: known?.description ?? '',
          discoveredLive: false
        };
      });
    }
    return FALLBACK_MODEL_DEFS.map(f => ({
      modelId: f.modelId,
      displayName: f.displayName,
      tierSummary: f.tierSummary,
      description: f.description,
      discoveredLive: false
    }));
  }
}
