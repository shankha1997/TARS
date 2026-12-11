import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { DashboardSummary } from './models';

/** Live setup progress shown in the sidebar and top bar. Pages call refresh() after mutations. */
@Injectable({ providedIn: 'root' })
export class SetupStatusService {
  private readonly api = inject(ApiService);
  readonly summary = signal<DashboardSummary | null>(null);
  readonly offline = signal(false);

  readonly steps = computed(() => {
    const s = this.summary();
    return [
      { key: 'teams', label: 'Create a team & lead', done: (s?.teams ?? 0) > 0, link: '/teams' },
      { key: 'projects', label: 'Register a project', done: (s?.projects ?? 0) > 0, link: '/projects' },
      { key: 'modules', label: 'Index a BRD/PRD', done: (s?.modulesWithBrd ?? 0) > 0, link: '/modules' }
    ];
  });
  readonly completed = computed(() => this.steps().filter(s => s.done).length);
  readonly setupDone = computed(() => this.completed() === this.steps().length);

  async refresh(): Promise<void> {
    try {
      this.summary.set(await this.api.summary());
      this.offline.set(false);
    } catch {
      this.offline.set(true);
    }
  }
}
