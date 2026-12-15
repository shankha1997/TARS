import { Injectable, inject } from '@angular/core';
import { VectorSettings, VectorSyncResult, VectorVerifyResult } from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class VectorApiService {
  private readonly client = inject(ApiClientService);

  vectorSettings(): Promise<VectorSettings> {
    return this.client.get<VectorSettings>('/vector/settings');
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
