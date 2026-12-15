import { Injectable, inject } from '@angular/core';
import { Analytics, AnalyticsDays } from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class AnalyticsApiService {
  private readonly client = inject(ApiClientService);

  analytics(days: AnalyticsDays, projectId?: number | null): Promise<Analytics> {
    const qs = new URLSearchParams({ days: String(days) });
    if (projectId) qs.set('projectId', String(projectId));
    return this.client.get<Analytics>(`/analytics?${qs.toString()}`);
  }
}
