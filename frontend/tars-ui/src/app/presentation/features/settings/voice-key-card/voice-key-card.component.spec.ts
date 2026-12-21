import { TestBed } from '@angular/core/testing';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { VoiceSettings } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { VoiceKeyCardComponent } from './voice-key-card.component';

const base: VoiceSettings = {
  hasApiKey: true,
  apiKeySource: 'env',
  apiKeyLast4: 'a1b2',
  isValidated: false,
  lastValidatedAt: null,
  storedKeyUnreadable: false,
  voiceId: 'JBFqnCBsd6RMkjVDRZzb',
  modelId: 'eleven_flash_v2_5'
};

async function render(settings: VoiceSettings, api: Record<string, unknown> = {}) {
  TestBed.configureTestingModule({
    imports: [VoiceKeyCardComponent],
    providers: [
      { provide: ApiService, useValue: { voiceSettings: vi.fn().mockResolvedValue(settings), ...api } },
      { provide: ToastService, useValue: { error: vi.fn(), success: vi.fn(), info: vi.fn() } },
      { provide: ConfirmService, useValue: { ask: vi.fn().mockResolvedValue(true) } },
      { provide: SetupStatusService, useValue: { refresh: vi.fn().mockResolvedValue(undefined) } }
    ]
  });
  const fixture = TestBed.createComponent(VoiceKeyCardComponent);
  fixture.detectChanges();
  await new Promise(r => setTimeout(r, 0));
  fixture.detectChanges();
  return fixture;
}

describe('VoiceKeyCardComponent', () => {
  it('shows the masked .env key as unverified with Test Connection and no Clear button', async () => {
    const el: HTMLElement = (await render(base)).nativeElement;
    expect(el.textContent).toContain('••••••••••••a1b2');
    expect(el.textContent).toContain('From .env');
    expect(el.querySelector('.pill')?.textContent).toContain('Unverified');
    expect(el.textContent).toContain('Test Connection');
    expect(el.textContent).not.toContain('Clear Key');
  });

  it('shows a saved, validated key with Clear Key', async () => {
    const el: HTMLElement = (await render({ ...base, apiKeySource: 'settings', isValidated: true, lastValidatedAt: new Date().toISOString() })).nativeElement;
    expect(el.querySelector('.pill')?.textContent).toContain('Validated');
    expect(el.textContent).toContain('Saved here');
    expect(el.textContent).toContain('Clear Key');
  });

  it('does not save a key that ElevenLabs rejects', async () => {
    const saveVoiceSettings = vi.fn();
    const validateVoiceKey = vi.fn().mockResolvedValue({ valid: false, message: 'Invalid API key', apiKeyLast4: '0000', checkedAt: '' });
    const fixture = await render(base, { saveVoiceSettings, validateVoiceKey });
    const c = fixture.componentInstance as any;
    c.keyInput = 'sk_typo_0000';
    await c.saveAndValidate();
    fixture.detectChanges();

    expect(validateVoiceKey).toHaveBeenCalledWith('sk_typo_0000');
    expect(saveVoiceSettings).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Invalid API key');
  });

  it('warns when the saved key cannot be decrypted', async () => {
    const el: HTMLElement = (await render({ ...base, storedKeyUnreadable: true })).nativeElement;
    expect(el.textContent).toContain("Saved key can't be read on this server");
  });
});
