import { Injectable, inject } from '@angular/core';
import { UsageSummary } from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class UsageApiService {
  private readonly client = inject(ApiClientService);

  usageSummary(projectId?: number | null, days = 7): Promise<UsageSummary> {
    const qs = new URLSearchParams({ days: String(days) });
    if (projectId) qs.set('projectId', String(projectId));
    return this.client.get<UsageSummary>(`/usage/summary?${qs.toString()}`);
  }
}
