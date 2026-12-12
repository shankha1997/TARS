import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { Project, UsageSummary } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';

@Component({
  selector: 'app-dashboard-page',
  imports: [RouterLink, EmptyStateComponent, IconComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Command Center</h1>
        <p>Monitor live Gemini connectivity, remaining model quota, vector search readiness, and jump straight into any chatbot project.</p>
      </div>

      @if (loading()) {
        <div class="card"><app-skeleton [rows]="4" /></div>
      } @else {
        @if (status.summary(); as s) {
          <!-- Live Status Strip + Quota Gauge -->
          <section class="status-strip card fade-in">
            <div class="strip-cell">
              <div class="xs muted">Gemini Engine</div>
              <div class="strip-val">
                @if (s.ai.hasApiKey && s.ai.isValidated) {
                  <span class="pill success live"><span class="dot"></span>Connected Live</span>
                } @else if (s.ai.isMock) {
                  <span class="pill warning"><span class="dot"></span>Mock Mode</span>
                } @else {
                  <span class="pill warning"><span class="dot"></span>Unverified Key</span>
                }
                <span class="code-chip">{{ s.ai.quotaTier }}</span>
              </div>
              <div class="xs muted" style="margin-top:4px">
                Model <span class="mono">{{ s.ai.defaultModel }}</span> · {{ s.ai.defaultAnalysisMode }}
              </div>
            </div>

            <div class="strip-cell">
              <div class="xs muted">Vector Store (Qdrant Cloud)</div>
              <div class="strip-val">
                @if (s.vectorStore.connected) {
                  <span class="pill info live"><span class="dot"></span>Qdrant Online</span>
                  <span class="code-chip tnum">{{ s.vectorStore.pointCount }} vectors</span>
                } @else if (s.vectorStore.enabled && !s.vectorStore.hasToken) {
                  <span class="pill warning"><span class="dot"></span>API Key Missing → SQL</span>
                } @else if (s.vectorStore.enabled) {
                  <span class="pill warning"><span class="dot"></span>Qdrant Offline → SQL</span>
                } @else {
                  <span class="pill accent"><span class="dot"></span>SQL Lexical RAG</span>
                }
              </div>
              <div class="xs muted mono" style="margin-top:4px">{{ s.vectorStore.collectionName }}</div>
            </div>

            <div class="strip-cell quota-cell">
              <div class="row between">
                <span class="xs muted">Active Model Quota Remaining ({{ s.ai.defaultModel }})</span>
                <span class="xs strong tnum">{{ s.todayUsage.activeModelRemainingPercent }}% RPD left</span>
              </div>
              <div class="meter-track" style="margin:8px 0 6px">
                <div class="meter-fill"
                     [class.warn]="s.todayUsage.activeModelRemainingPercent < 30 && s.todayUsage.activeModelRemainingPercent >= 10"
                     [class.danger]="s.todayUsage.activeModelRemainingPercent < 10"
                     [style.width.%]="s.todayUsage.activeModelRemainingPercent"></div>
              </div>
              <div class="row between xs muted tnum">
                <span>{{ s.todayUsage.activeModelRemainingRpd }} / {{ s.todayUsage.activeModelLimitRpd }} RPD remaining</span>
                @if (activeRpm(); as rpm) {
                  <span>{{ rpm.remainingRpm }}/{{ rpm.limitRpm }} RPM · {{ s.todayUsage.tokens }} tok today</span>
                } @else {
                  <span>{{ s.todayUsage.requests }} req · {{ s.todayUsage.tokens }} tok today</span>
                }
              </div>
            </div>
          </section>

          <!-- KPI Grid -->
          <section class="stat-grid" style="margin-top:16px">
            <div class="stat">
              <div class="stat-label"><app-icon name="layers" [size]="14" /> Active Projects</div>
              <div class="stat-value tnum">{{ s.activeProjects }} <span class="small muted">/ {{ s.projects }}</span></div>
            </div>
            <div class="stat">
              <div class="stat-label"><app-icon name="fileText" [size]="14" /> Indexed Documents</div>
              <div class="stat-value tnum">{{ s.documents }} <span class="small muted">· {{ s.chunks }} chunks</span></div>
            </div>
            <div class="stat">
              <div class="stat-label"><app-icon name="image" [size]="14" /> Visual SOP Figures</div>
              <div class="stat-value tnum">{{ s.images }} <span class="small muted">· {{ s.chunks }} chunks</span></div>
            </div>
            <div class="stat">
              <div class="stat-label"><app-icon name="messageSquare" [size]="14" /> Chat Sessions</div>
              <div class="stat-value tnum">{{ s.chatSessions }} <span class="small muted">· {{ s.chatMessages }} msgs</span></div>
            </div>
          </section>
        }

        <!-- Quick Launch Projects -->
        <section style="margin-top:22px">
          <div class="row between" style="margin-bottom:12px">
            <div>
              <h2 class="section-heading">Project Quick Launch</h2>
              <p class="xs muted">Jump directly to live grounded chat testing, document indexing, or copy the REST endpoint.</p>
            </div>
            <a class="btn btn-secondary btn-sm" routerLink="/projects"><app-icon name="layers" [size]="14" /> Manage Projects</a>
          </div>

          @if (projects().length === 0) {
            <div class="card">
              <app-empty-state icon="layers" title="No chatbot projects yet"
                description="Create your first project to generate a dedicated /api/v1/projects/{slug}/chat endpoint and project API key.">
                <a class="btn btn-primary" routerLink="/projects" [queryParams]="{ new: 1 }"><app-icon name="plus" /> Create Project</a>
              </app-empty-state>
            </div>
          } @else {
            <div class="grid-3">
              @for (p of projects(); track p.projectId) {
                <article class="card proj-card fade-in">
                  <div class="card-body">
                    <div class="row between" style="align-items:flex-start">
                      <div class="grow" style="min-width:0">
                        <div class="card-title truncate">{{ p.projectName }}</div>
                        <div class="row" style="margin-top:4px;gap:6px">
                          <span class="code-chip">{{ p.projectCode }}</span>
                          <span class="pill" [class.success]="p.isActive" [class.neutral]="!p.isActive">
                            <span class="dot"></span>{{ p.isActive ? 'Active' : 'Inactive' }}
                          </span>
                        </div>
                      </div>
                      <span class="pill accent">{{ p.defaultAnalysisMode }}</span>
                    </div>

                    @if (p.description) {
                      <p class="small muted proj-desc">{{ p.description }}</p>
                    }

                    <div class="proj-metrics tnum xs muted">
                      <span>{{ p.documentCount }} docs</span>
                      <span>{{ p.imageCount }} visuals</span>
                      <span>{{ p.chatSessionCount }} chats</span>
                    </div>
                  </div>
                  <div class="card-footer proj-actions">
                    <a class="btn btn-primary btn-sm" [routerLink]="['/playground', p.projectCode]">
                      <app-icon name="messageSquare" [size]="13" /> Test Chat
                    </a>
                    <a class="btn btn-secondary btn-sm" routerLink="/knowledge" [queryParams]="{ project: p.projectId }">
                      <app-icon name="upload" [size]="13" /> Upload Docs
                    </a>
                    <button type="button" class="btn btn-ghost btn-sm" (click)="copyEndpoint(p.projectCode)" title="Copy chat endpoint">
                      <app-icon name="copy" [size]="13" /> Endpoint
                    </button>
                  </div>
                </article>
              }
            </div>
          }
        </section>
      }
    </div>
  `,
  styles: [`
    .status-strip { display: grid; grid-template-columns: 1fr 1fr 1.4fr; overflow: hidden; }
    .strip-cell { padding: 16px 18px; border-right: 1px solid var(--border); min-width: 0; }
    .strip-cell:last-child { border-right: 0; }
    .strip-val { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; margin-top: 6px; }
    .section-heading { font-size: 16px; font-weight: 700; }
    .proj-card { display: flex; flex-direction: column; justify-content: space-between; }
    .proj-desc { margin-top: 10px; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
    .proj-metrics { display: flex; gap: 10px; flex-wrap: wrap; margin-top: 12px; padding-top: 10px; border-top: 1px solid var(--border); }
    .proj-actions { display: flex; gap: 6px; flex-wrap: wrap; }
    @media (max-width: 980px) {
      .status-strip { grid-template-columns: 1fr; }
      .strip-cell { border-right: 0; border-bottom: 1px solid var(--border); }
      .strip-cell:last-child { border-bottom: 0; }
    }
  `]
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
    usePage({ section: 'Workspace', title: 'Command Center', action: { label: 'New Project', icon: 'plus', run: () => void this.router.navigate(['/projects'], { queryParams: { new: 1 } }) } });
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
      await navigator.clipboard.writeText(this.api.chatEndpoint(projectCode));
      this.toast.success('Endpoint copied', this.api.chatEndpoint(projectCode));
    } catch {
      this.toast.error('Clipboard unavailable');
    }
  }
}
