import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AnalysisMode, AnalysisModeInfo, AvailableModel, ModelQuotaStatus } from '../../../../domain/models';
import { ModelEffortPickerComponent } from './model-effort-picker.component';

@Component({
  imports: [ModelEffortPickerComponent],
  template: `
    <app-model-effort-picker
      [models]="models()"
      [quotas]="quotas()"
      [analysisModes]="analysisModes()"
      [selectedModel]="selectedModel()"
      [analysisMode]="analysisMode()"
      (selectedModelChange)="selectedModel.set($event)"
      (analysisModeChange)="analysisMode.set($event)"
    />
  `
})
class PickerHostComponent {
  readonly models = signal<AvailableModel[]>([
    {
      modelId: 'gemini-3.5-flash-lite',
      displayName: 'Gemini 3.5 Flash-Lite',
      recommendedMode: 'Fast',
      tierSummary: 'Fast · High Quota',
      description: 'Quick lookup',
      isEmbedding: false,
      discoveredLive: false,
      effectiveLimits: { rpm: 15, rpd: 1000, tpm: 250000 }
    },
    {
      modelId: 'gemini-3.8-flash',
      displayName: 'Gemini 3.8 Flash',
      recommendedMode: 'Balanced',
      tierSummary: 'Balanced · Recommended',
      description: 'Default depth',
      isEmbedding: false,
      discoveredLive: false,
      effectiveLimits: { rpm: 10, rpd: 250, tpm: 250000 }
    },
    {
      modelId: 'gemini-4-hydrogen',
      displayName: 'Gemini 4 Hydrogen',
      recommendedMode: 'Deep',
      tierSummary: 'Deep Analysis',
      description: 'Multi-doc synthesis',
      isEmbedding: false,
      discoveredLive: true,
      effectiveLimits: { rpm: 5, rpd: 100, tpm: 250000 }
    },
    {
      modelId: 'gemini-embedding-001',
      displayName: 'Gemini Embedding 001',
      recommendedMode: 'Balanced',
      tierSummary: 'Vector Embeddings',
      description: 'Embeddings only',
      isEmbedding: true,
      discoveredLive: false,
      effectiveLimits: { rpm: 100, rpd: 1000, tpm: 30000 }
    }
  ]);

  readonly quotas = signal<ModelQuotaStatus[]>([
    {
      modelId: 'gemini-3.8-flash',
      displayName: 'Gemini 3.8 Flash',
      analysisMode: 'Balanced',
      isEmbedding: false,
      usedTodayRequests: 0,
      limitRpd: 250,
      remainingRpd: 250,
      remainingRpdPercent: 100,
      usedLastMinuteRequests: 0,
      limitRpm: 10,
      remainingRpm: 10,
      usedTodayTokens: 0,
      usedLastMinuteTokens: 0,
      limitTpm: 250000,
      remainingTpm: 250000,
      isRateLimited: false,
      cooldownSecondsRemaining: 0
    },
    {
      modelId: 'gemini-4-hydrogen',
      displayName: 'Gemini 4 Hydrogen',
      analysisMode: 'Deep',
      isEmbedding: false,
      usedTodayRequests: 80,
      limitRpd: 100,
      remainingRpd: 20,
      remainingRpdPercent: 20,
      usedLastMinuteRequests: 0,
      limitRpm: 5,
      remainingRpm: 5,
      usedTodayTokens: 0,
      usedLastMinuteTokens: 0,
      limitTpm: 250000,
      remainingTpm: 250000,
      isRateLimited: false,
      cooldownSecondsRemaining: 0
    }
  ]);

  readonly analysisModes = signal<AnalysisModeInfo[]>([
    { mode: 'Deep', label: 'Deep', defaultModel: 'gemini-4-hydrogen', topK: 12, maxVisuals: 8, description: 'Deep mode' }
  ]);

  readonly selectedModel = signal('gemini-3.8-flash');
  readonly analysisMode = signal<AnalysisMode>('Balanced');
}

describe('ModelEffortPickerComponent', () => {
  it('renders unified "Model (Effort)" label and excludes embedding models', () => {
    TestBed.configureTestingModule({ imports: [PickerHostComponent] });
    const fixture = TestBed.createComponent(PickerHostComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const trigger = el.querySelector('.me-trigger') as HTMLButtonElement;
    expect(trigger.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 3.8 Flash (Balanced)');
    expect(el.querySelector('.me-popover')).toBeNull();

    trigger.click();
    fixture.detectChanges();

    const rows = Array.from(el.querySelectorAll('.me-model-row'));
    expect(rows.length).toBe(4);
    expect(rows[0].textContent).toContain('Auto');
    expect(rows.some(r => r.textContent?.includes('Gemini Embedding 001'))).toBe(false);
    expect(rows[2].textContent).toContain('100%');
    expect(rows[3].textContent).toContain('20%');
  });

  it('offers Auto first and emits "auto" when picked', () => {
    TestBed.configureTestingModule({ imports: [PickerHostComponent] });
    const fixture = TestBed.createComponent(PickerHostComponent);
    const host = fixture.componentInstance;
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    (el.querySelector('.me-model-row') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(host.selectedModel()).toBe('auto');
    expect(el.querySelector('.me-trigger')?.textContent?.trim()).toBe('Auto');

    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    const effortBtns = Array.from(el.querySelectorAll<HTMLButtonElement>('.me-effort-btn'));
    expect(effortBtns.length).toBe(4);
    expect(effortBtns.every(b => b.disabled)).toBe(true);
    expect(el.querySelector('.me-effort-btn.active')).toBeNull();
  });

  it('decouples effort and model selection so neither overwrites the other', () => {
    TestBed.configureTestingModule({ imports: [PickerHostComponent] });
    const fixture = TestBed.createComponent(PickerHostComponent);
    fixture.detectChanges();

    const host = fixture.componentInstance;
    const el = fixture.nativeElement as HTMLElement;
    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();

    // Pick Deep effort -> selectedModel remains gemini-3.8-flash; popover stays open
    const effortButtons = Array.from(el.querySelectorAll('.me-effort-btn')) as HTMLButtonElement[];
    const deepBtn = effortButtons.find(b => b.textContent?.trim() === 'Deep')!;
    deepBtn.click();
    fixture.detectChanges();

    expect(host.analysisMode()).toBe('Deep');
    expect(host.selectedModel()).toBe('gemini-3.8-flash');
    expect(el.querySelector('.me-trigger')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 3.8 Flash (Deep)');
    expect(el.querySelector('.me-effort-section')?.textContent).toContain('TopK 12 · 8 visuals');
    expect(el.querySelector('.me-popover')).toBeTruthy();

    // Pick Gemini 4 Hydrogen -> analysisMode remains Deep; popover closes
    const modelRows = Array.from(el.querySelectorAll('.me-model-row')) as HTMLButtonElement[];
    const hydrogenRow = modelRows.find(r => r.textContent?.includes('Gemini 4 Hydrogen'))!;
    hydrogenRow.click();
    fixture.detectChanges();

    expect(host.selectedModel()).toBe('gemini-4-hydrogen');
    expect(host.analysisMode()).toBe('Deep');
    expect(el.querySelector('.me-popover')).toBeNull();
    expect(el.querySelector('.me-trigger')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 4 Hydrogen (Deep)');
  });

  it('maps StrictVisual to Precision label and closes on Escape or outside click', () => {
    TestBed.configureTestingModule({ imports: [PickerHostComponent] });
    const fixture = TestBed.createComponent(PickerHostComponent);
    const host = fixture.componentInstance;
    host.analysisMode.set('StrictVisual');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.me-trigger')?.textContent?.replace(/\s+/g, ' ').trim()).toBe(
      'Gemini 3.8 Flash (Precision)'
    );

    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('.me-popover')).toBeTruthy();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(el.querySelector('.me-popover')).toBeNull();

    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('.me-popover')).toBeTruthy();

    document.body.click();
    fixture.detectChanges();
    expect(el.querySelector('.me-popover')).toBeNull();
  });

  it('falls back to built-in model metadata when availableModels is empty', () => {
    TestBed.configureTestingModule({ imports: [PickerHostComponent] });
    const fixture = TestBed.createComponent(PickerHostComponent);
    const host = fixture.componentInstance;
    host.models.set([]);
    host.quotas.set([]);
    host.selectedModel.set('gemini-4-neon');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.me-trigger')?.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 4 Neon (Balanced)');

    (el.querySelector('.me-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelectorAll('.me-model-row').length).toBeGreaterThanOrEqual(6);
  });
});
