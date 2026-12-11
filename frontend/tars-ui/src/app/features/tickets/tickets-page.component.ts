import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { Project, TicketSummary } from '../../core/models';
import { usePage } from '../../core/page.service';
import { isOpen } from '../../core/ticket-meta';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { StatusBadgeComponent } from '../../shared/status-badge.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';

type Filter = 'all' | 'open' | 'awaiting' | 'escalated' | 'resolved';

const AWAITING = ['AwaitingFix', 'PendingUserConfirm', 'NeedsMoreInfo', 'RetestQueued'];
const RESOLVED = ['Closed', 'NoIssueFound', 'ExpectedBehaviorClosed', 'ChangeRequestRouted', 'WontFix', 'SupportToolIssue'];

@Component({
  selector: 'app-tickets-page',
  imports: [RouterLink, EmptyStateComponent, IconComponent, SkeletonComponent, StatusBadgeComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Support Tickets</h1>
        <p>Every issue reported from the HRMS flows through BRD triage, automated reproduction and developer/reporter confirmation.</p>
      </div>

      @if (loading()) {
        <div class="card"><app-skeleton [rows]="5" /></div>
      } @else if (projects().length === 0) {
        <div class="card">
          <app-empty-state icon="layers" title="No project registered yet"
            description="Tickets arrive from a registered HRMS project. Create your project, assign a team and index the BRDs first.">
            <a class="btn btn-primary" routerLink="/projects" [queryParams]="{ new: 1 }"><app-icon name="layers" /> Go to Project Master</a>
          </app-empty-state>
        </div>
      } @else {
        <div class="stat-grid" style="margin-bottom:16px">
          <div class="stat"><div class="stat-label"><app-icon name="inbox" [size]="13" /> Open</div><div class="stat-value">{{ counts().open }}</div></div>
          <div class="stat"><div class="stat-label"><app-icon name="clock" [size]="13" /> Awaiting action</div><div class="stat-value">{{ counts().awaiting }}</div></div>
          <div class="stat"><div class="stat-label"><app-icon name="zap" [size]="13" /> In progress</div><div class="stat-value">{{ counts().inFlight }}</div></div>
          <div class="stat"><div class="stat-label"><app-icon name="alert" [size]="13" /> Escalated</div><div class="stat-value">{{ counts().escalated }}</div></div>
          <div class="stat"><div class="stat-label"><app-icon name="checkCircle" [size]="13" /> Resolved</div><div class="stat-value">{{ counts().resolved }}</div></div>
        </div>

        <div class="card">
          <div class="card-header filters">
            <div class="tabs" role="tablist">
              @for (f of filters; track f.key) {
                <button class="tab" role="tab" [class.active]="filter() === f.key" [attr.aria-selected]="filter() === f.key" (click)="filter.set(f.key)">
                  {{ f.label }} <span class="count-badge">{{ countFor(f.key) }}</span>
                </button>
              }
            </div>
            <div class="row" style="gap:8px">
              @if (projects().length > 1) {
                <select class="select" style="width:180px" (change)="projectFilter.set(+$any($event.target).value || null)" aria-label="Filter by project">
                  <option value="">All projects</option>
                  @for (p of projects(); track p.projectId) { <option [value]="p.projectId">{{ p.projectCode }}</option> }
                </select>
              }
              <div class="input-wrap" style="width:240px">
                <input class="input" [value]="search()" (input)="search.set($any($event.target).value)" placeholder="Search code, text, reporter" aria-label="Search tickets" />
                <span class="input-action muted" style="right:12px"><app-icon name="search" [size]="14" /></span>
              </div>
            </div>
          </div>

          @if (tickets().length === 0) {
            <app-empty-state icon="inbox" title="No tickets yet"
              description="Connect the HRMS “Report Issue” widget to POST /api/hrms/issues, or send a test issue to see the full triage flow.">
              <a class="btn btn-primary" routerLink="/integration" [queryParams]="{ test: 1 }"><app-icon name="send" /> Send a test issue</a>
              <a class="btn btn-secondary" routerLink="/integration"><app-icon name="plug" /> HRMS API & Kit</a>
            </app-empty-state>
          } @else if (visible().length === 0) {
            <app-empty-state icon="search" title="No tickets match" description="Try a different filter or search term.">
              <button class="btn btn-secondary" (click)="filter.set('all'); search.set('')">Clear filters</button>
            </app-empty-state>
          } @else {
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Ticket</th><th>Issue</th><th>Triage</th><th>Status</th><th>Reporter</th><th>Updated</th></tr></thead>
                <tbody>
                  @for (t of visible(); track t.ticketId) {
                    <tr class="clickable" (click)="open(t)" (keydown.enter)="open(t)" tabindex="0">
                      <td class="nowrap"><span class="code-chip">{{ t.ticketCode }}</span><div class="cell-sub">{{ t.projectCode }}</div></td>
                      <td class="fill">
                        <div class="cell-title truncate">{{ t.description }}</div>
                        <div class="cell-sub truncate">{{ t.moduleName || 'Unmatched module' }} · <span class="mono">{{ t.routePath || '/' }}</span></div>
                      </td>
                      <td>
                        <div class="row wrap" style="gap:4px">
                          <app-status-badge kind="triage" [value]="t.triageType" />
                          @if (t.triageType === 'Bug') { <app-status-badge kind="triage" [value]="t.actionType" /> }
                        </div>
                      </td>
                      <td class="nowrap"><app-status-badge [value]="t.status" /></td>
                      <td class="small secondary"><div class="truncate" style="max-width:200px" [title]="t.reporterEmail || ''">{{ t.reporterEmail || '—' }}</div></td>
                      <td class="small muted tnum" style="white-space:nowrap">{{ t.updatedAt | timeAgo }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
        </div>
      }
    </div>
  `,
  styles: [`
    .filters { flex-wrap: wrap; }
    .filters > .row { flex-wrap: wrap; justify-content: flex-end; }
    @media (max-width: 640px) { .filters > .row, .filters > .row > * { width: 100% !important; } }
  `]
})
export class TicketsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly tickets = signal<TicketSummary[]>([]);
  protected readonly projects = signal<Project[]>([]);
  protected readonly loading = signal(true);
  protected readonly filter = signal<Filter>('all');
  protected readonly search = signal('');
  protected readonly projectFilter = signal<number | null>(null);
  protected readonly filters: { key: Filter; label: string }[] = [
    { key: 'all', label: 'All' }, { key: 'open', label: 'Open' }, { key: 'awaiting', label: 'Awaiting' },
    { key: 'escalated', label: 'Escalated' }, { key: 'resolved', label: 'Resolved' }
  ];

  private readonly scoped = computed(() => {
    const pid = this.projectFilter();
    return pid ? this.tickets().filter(t => t.projectId === pid) : this.tickets();
  });

  protected readonly counts = computed(() => {
    const list = this.scoped();
    return {
      all: list.length,
      open: list.filter(t => isOpen(t.status)).length,
      awaiting: list.filter(t => AWAITING.includes(t.status)).length,
      inFlight: list.filter(t => ['New', 'Analyzing', 'Reproducing', 'Retesting'].includes(t.status)).length,
      escalated: list.filter(t => t.status === 'Escalated' || t.status === 'Error').length,
      resolved: list.filter(t => RESOLVED.includes(t.status)).length
    };
  });

  protected readonly visible = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.scoped().filter(t => {
      const f = this.filter();
      const inFilter = f === 'all' ? true : f === 'open' ? isOpen(t.status) : f === 'awaiting' ? AWAITING.includes(t.status)
        : f === 'escalated' ? (t.status === 'Escalated' || t.status === 'Error') : RESOLVED.includes(t.status);
      if (!inFilter) return false;
      if (!q) return true;
      return [t.ticketCode, t.description, t.reporterEmail, t.moduleName, t.routePath].some(v => (v ?? '').toLowerCase().includes(q));
    });
  });

  constructor() {
    usePage({ section: 'Operations', title: 'Support Tickets', action: { label: 'Send test issue', icon: 'send', run: () => void this.router.navigate(['/integration'], { queryParams: { test: 1 } }) } });
    void this.load(true);
    const timer = setInterval(() => void this.load(false), 5000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected countFor(f: Filter): number {
    const c = this.counts();
    return f === 'all' ? c.all : f === 'open' ? c.open : f === 'awaiting' ? c.awaiting : f === 'escalated' ? c.escalated : c.resolved;
  }

  private async load(first: boolean): Promise<void> {
    try {
      if (first) this.projects.set(await this.api.projects());
      this.tickets.set(await this.api.tickets());
    } catch (e) {
      if (first) this.toast.error('Could not load tickets', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected open(t: TicketSummary): void { void this.router.navigate(['/tickets', t.ticketCode]); }
}
