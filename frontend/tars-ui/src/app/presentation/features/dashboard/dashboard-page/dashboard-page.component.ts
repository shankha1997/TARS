import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { Project, UsageSummary } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { AtomAgentComponent } from '../../../shared/components/atom-agent/atom-agent.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';

@Component({
  selector: 'app-dashboard-page',
  imports: [RouterLink, AtomAgentComponent, EmptyStateComponent, IconComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss'
})
export class DashboardPageComponent {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  protected readonly status = inject(SetupStatusService);

  protected readonly loading = signal(true);
  protected readonly projects = signal<Project[]>([]);
  protected readonly usage = signal<UsageSummary | null>(null);

  protected activeRpm() {
    const s = this.status.summary();
    const u = this.usage();
    if (!s || !u) return null;
    return u.models.find(m => m.modelId.toLowerCase() === s.ai.defaultModel.toLowerCase()) ?? u.models[0] ?? null;
  }

  constructor() {
    usePage({
      section: 'Workspace',
      title: 'Command Center',
      action: { label: 'New Project', icon: 'plus', run: () => void this.router.navigate(['/projects'], { queryParams: { new: 1 } }) }
    });
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const [_, projects, usage] = await Promise.all([
        this.status.refresh(),
        this.api.projects(),
        this.api.usageSummary(null, 1)
      ]);
      this.projects.set(projects);
      this.usage.set(usage);
    } catch (e) {
      this.toast.error('Could not load dashboard', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected async copyEndpoint(projectCode: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.api.chatStreamEndpoint(projectCode));
      this.toast.success('Endpoint copied', this.api.chatStreamEndpoint(projectCode));
    } catch {
      this.toast.error('Clipboard unavailable');
    }
  }
}
