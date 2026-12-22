import { Injectable, inject } from '@angular/core';
import {
  AiKeyValidationResult,
  AiSettings,
  AiSettingsUpdate,
  SupabaseCheckResult,
  SupabaseConnect,
  SupabaseSettings,
  VoiceKeyValidationResult,
  VoiceSettings,
  VoiceSettingsUpdate
} from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class SettingsApiService {
  private readonly client = inject(ApiClientService);

  aiSettings(): Promise<AiSettings> {
    return this.client.get<AiSettings>('/settings/ai');
  }

  saveAiSettings(body: AiSettingsUpdate): Promise<AiSettings> {
    return this.client.put<AiSettings>('/settings/ai', body);
  }

  validateAiKey(apiKey?: string | null): Promise<AiKeyValidationResult> {
    return this.client.post<AiKeyValidationResult>('/settings/ai/validate', { apiKey: apiKey ?? null });
  }

  voiceSettings(): Promise<VoiceSettings> {
    return this.client.get<VoiceSettings>('/settings/voice');
  }

  saveVoiceSettings(body: VoiceSettingsUpdate): Promise<VoiceSettings> {
    return this.client.put<VoiceSettings>('/settings/voice', body);
  }

  validateVoiceKey(apiKey?: string | null): Promise<VoiceKeyValidationResult> {
    return this.client.post<VoiceKeyValidationResult>('/settings/voice/validate', { apiKey: apiKey ?? null });
  }

  supabaseSettings(): Promise<SupabaseSettings> {
    return this.client.get<SupabaseSettings>('/settings/supabase');
  }

  connectSupabase(body: SupabaseConnect): Promise<SupabaseCheckResult> {
    return this.client.put<SupabaseCheckResult>('/settings/supabase', body);
  }

  validateSupabase(): Promise<SupabaseCheckResult> {
    return this.client.post<SupabaseCheckResult>('/settings/supabase/validate', {});
  }

  disconnectSupabase(): Promise<SupabaseSettings> {
    return this.client.del<SupabaseSettings>('/settings/supabase');
  }
}
