import { Injectable, inject } from '@angular/core';
import { AiKeyValidationResult, AiSettings, AiSettingsUpdate } from '../../domain/models';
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
}
