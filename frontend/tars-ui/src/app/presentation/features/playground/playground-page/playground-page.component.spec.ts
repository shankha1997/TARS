import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlaygroundPageComponent } from './playground-page.component';

describe('PlaygroundPageComponent', () => {
  it('should create redesigned playground header, scope controls, and session drawer trigger', () => {
    TestBed.configureTestingModule({
      imports: [PlaygroundPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(PlaygroundPageComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance).toBeTruthy();
    expect(el.querySelector('#pg-project')).toBeTruthy();
    expect(el.querySelector('#pg-doc')).toBeTruthy();
    expect(el.textContent).toContain('History');
    expect(el.textContent).toContain('New Chat');
  });

  it('renders unified Model (Effort) picker in composer toolbar and updates Model & Effort independently', async () => {
    TestBed.configureTestingModule({
      imports: [PlaygroundPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PlaygroundPageComponent);
    fixture.detectChanges();

    http.expectOne(r => r.url.endsWith('/api/projects')).flush([
      {
        projectId: 1,
        projectCode: 'hrms',
        projectName: 'HRMS',
        description: 'HRMS SOPs',
        projectApiKeyPrefix: 'tars_pk_test',
        defaultModel: 'gemini-3.8-flash',
        defaultAnalysisMode: 'Balanced',
        strictnessThreshold: 0.55,
        includeVisualExamples: true,
        isActive: true,
        documentCount: 2,
        chunkCount: 10,
        imageCount: 4,
        chatSessionCount: 1,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString()
      }
    ]);
    http.expectOne(r => r.url.includes('/api/usage/summary')).flush({
      quotaTier: 'Free',
      activeModel: 'gemini-3.8-flash',
      totalRequests: 0,
      totalTokens: 0,
      errorCount: 0,
      avgLatencyMs: 0,
      models: [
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
          usedTodayRequests: 0,
          limitRpd: 100,
          remainingRpd: 100,
          remainingRpdPercent: 100,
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
      ],
      dailySeries: [],
      byProject: []
    });

    await new Promise(resolve => setTimeout(resolve, 0));
    http.expectOne(r => r.url.endsWith('/api/projects/1/documents')).flush([]);
    await new Promise(resolve => setTimeout(resolve, 0));
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.pg-mode-tabs')).toBeNull();
    expect(el.querySelector('.composer-model-select')).toBeNull();

    const trigger = el.querySelector('.me-trigger') as HTMLButtonElement;
    expect(trigger).toBeTruthy();
    expect(trigger.textContent?.replace(/\s+/g, ' ').trim()).toBe('Auto');
    expect(el.querySelector('.visual-toggle')).toBeTruthy();

    trigger.click();
    fixture.detectChanges();

    // Auto picks the effort itself, so a model comes first and then the effort.
    const hydrogenRow = Array.from(el.querySelectorAll('.me-model-row')).find(r =>
      r.textContent?.includes('Gemini 4 Hydrogen')
    ) as HTMLButtonElement;
    hydrogenRow.click();
    fixture.detectChanges();
    expect(trigger.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 4 Hydrogen (Balanced)');
    expect(el.querySelector('.me-popover')).toBeNull();

    trigger.click();
    fixture.detectChanges();
    const deepBtn = Array.from(el.querySelectorAll('.me-effort-btn')).find(
      b => b.textContent?.trim() === 'Deep'
    ) as HTMLButtonElement;
    deepBtn.click();
    fixture.detectChanges();
    expect(trigger.textContent?.replace(/\s+/g, ' ').trim()).toBe('Gemini 4 Hydrogen (Deep)');
  });
});
