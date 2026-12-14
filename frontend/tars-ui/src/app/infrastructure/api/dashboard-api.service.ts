import { Injectable, inject } from '@angular/core';
import { DashboardSummary } from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class DashboardApiService {
  private readonly client = inject(ApiClientService);

  summary(): Promise<DashboardSummary> {
    return this.client.get<DashboardSummary>('/dashboard/summary');
  }
}
