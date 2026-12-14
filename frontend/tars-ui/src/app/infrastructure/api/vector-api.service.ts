import { Injectable, inject } from '@angular/core';
import {
  VectorSettings,
  VectorSettingsUpdate,
  VectorSyncResult,
  VectorTokenValidate,
  VectorVerifyResult
} from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class VectorApiService {
  private readonly client = inject(ApiClientService);

  vectorSettings(): Promise<VectorSettings> {
    return this.client.get<VectorSettings>('/vector/settings');
  }

  saveVectorSettings(body: VectorSettingsUpdate): Promise<VectorSettings> {
    return this.client.put<VectorSettings>('/vector/settings', body);
  }

  validateVectorSettings(body?: VectorTokenValidate | null): Promise<VectorVerifyResult> {
    return this.client.post<VectorVerifyResult>('/vector/settings/validate', body ?? {});
  }

  verifyVectorConnection(): Promise<VectorVerifyResult> {
    return this.client.get<VectorVerifyResult>('/vector/verify');
  }

  syncProjectVectors(id: number): Promise<VectorSyncResult> {
    return this.client.post<VectorSyncResult>(`/projects/${id}/vector/sync`, {});
  }

  syncAllVectors(): Promise<VectorSyncResult> {
    return this.client.post<VectorSyncResult>('/vector/sync', {});
  }
}
