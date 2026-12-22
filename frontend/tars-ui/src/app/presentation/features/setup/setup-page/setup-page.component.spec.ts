import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { SetupPageComponent } from './setup-page.component';

function setup(connected: boolean, api: Record<string, unknown> = {}) {
  TestBed.configureTestingModule({
    imports: [SetupPageComponent],
    providers: [
      provideRouter([]),
      { provide: ApiService, useValue: { voiceSettings: vi.fn().mockResolvedValue({ hasApiKey: false, isValidated: false }), ...api } },
      {
        provide: SetupStatusService,
        useValue: {
          refresh: vi.fn().mockResolvedValue(undefined),
          offline: signal(false),
          aiSettings: signal(null),
          supabase: signal({ connected, source: connected ? 'env' : null, projectUrl: 'https://x.supabase.co', host: 'x', keyLast4: '1234' })
        }
      }
    ]
  });
  return TestBed.createComponent(SetupPageComponent);
}

async function settle(fixture: ReturnType<typeof setup>) {
  await fixture.whenStable();
  fixture.detectChanges();
  await fixture.whenStable();
}

async function submitGeminiKey(fixture: ReturnType<typeof setup>, key: string) {
  await settle(fixture);
  const input = fixture.nativeElement.querySelector('#key-gemini') as HTMLInputElement;
  input.value = key;
  input.dispatchEvent(new Event('input'));
  fixture.detectChanges();
  input.closest('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
  await settle(fixture);
}

describe('SetupPageComponent', () => {
  it('locks Gemini and ElevenLabs until Supabase is connected', async () => {
    const fixture = setup(false);
    await settle(fixture);
    const el = fixture.nativeElement as HTMLElement;
    expect((el.querySelector('#key-gemini') as HTMLInputElement).disabled).toBe(true);
    expect((el.querySelector('#key-voice') as HTMLInputElement).disabled).toBe(true);
    expect(el.textContent).toContain('0 of 3 connected');
  });

  it('never saves a key the provider rejects, and shows why', async () => {
    const saveAiSettings = vi.fn();
    const fixture = setup(true, {
      validateAiKey: vi.fn().mockResolvedValue({ valid: false, message: 'API key not valid' }),
      saveAiSettings
    });
    await submitGeminiKey(fixture, 'bad-key');
    expect(saveAiSettings).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('API key not valid');
  });

  it('saves an accepted key and clears the field', async () => {
    const saveAiSettings = vi.fn().mockResolvedValue({});
    const fixture = setup(true, { validateAiKey: vi.fn().mockResolvedValue({ valid: true, message: 'Connected' }), saveAiSettings });
    await submitGeminiKey(fixture, ' good-key ');
    expect(saveAiSettings).toHaveBeenCalledWith({ apiKey: 'good-key' });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect((fixture.nativeElement.querySelector('#key-gemini') as HTMLInputElement).value).toBe('');
    });
  });
});
