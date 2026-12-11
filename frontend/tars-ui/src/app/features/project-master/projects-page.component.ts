import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { Project, ProjectUpsert, Team } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { DrawerComponent } from '../../shared/drawer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';

const URL_PATTERN = /^https?:\/\/[^\s]+$/i;

@Component({
  selector: 'app-projects-page',
  imports: [ReactiveFormsModule, RouterLink, DrawerComponent, EmptyStateComponent, IconComponent, SkeletonComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Project Master</h1>
        <p>Register each HRMS application the agent supports — its base URL, the team that receives bug emails, and a test login Playwright uses to reproduce issues.</p>
      </div>

      @if (!status.setupDone() && !loading()) {
        <div class="card guide fade-in">
          @for (s of status.steps(); track s.key; let i = $index) {
            <a class="guide-step" [class.done]="s.done" [routerLink]="s.link">
              <span class="guide-num">@if (s.done) { <app-icon name="check" [size]="13" [stroke]="2.5" /> } @else { {{ i + 1 }} }</span>
              <span class="grow"><span class="strong">{{ s.label }}</span><span class="xs muted block">{{ hints[i] }}</span></span>
              <app-icon name="chevronRight" [size]="14" class="muted" />
            </a>
          }
        </div>
      }

      <div class="card">
        @if (loading()) {
          <app-skeleton [rows]="4" />
        } @else if (projects().length === 0) {
          @if (teams().length === 0) {
            <app-empty-state icon="layers" title="Start by creating a team"
              description="Every project routes bug and change-request emails to a team and its lead. Create a team first, then register your HRMS project here.">
              <a class="btn btn-primary" routerLink="/teams" [queryParams]="{ new: 1 }"><app-icon name="users" /> Create a team</a>
              <button class="btn btn-secondary" (click)="openCreate()"><app-icon name="plus" /> New project anyway</button>
            </app-empty-state>
          } @else {
            <app-empty-state icon="layers" title="Create your first project"
              description="Add the HRMS base URL, assign a team and store a test login so the QA agent can sign in and reproduce issues automatically.">
              <button class="btn btn-primary" (click)="openCreate()"><app-icon name="plus" /> New project</button>
            </app-empty-state>
          }
        } @else {
          <div class="card-header">
            <div><div class="card-title">Projects</div><div class="card-subtitle tnum">{{ projects().length }} registered · {{ activeCount() }} active</div></div>
          </div>
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Project</th><th>Base URL</th><th>Team</th><th>Test login</th><th class="tnum">Modules</th><th class="tnum">Tickets</th><th>Status</th><th></th></tr></thead>
              <tbody>
                @for (p of projects(); track p.projectId) {
                  <tr>
                    <td>
                      <div class="cell-title name">{{ p.projectName }}</div>
                      <div class="cell-sub row nowrap" style="gap:6px"><span class="code-chip">{{ p.projectCode }}</span><span>updated {{ p.updatedAt | timeAgo }}</span></div>
                    </td>
                    <td class="fill"><a class="mono small cell-url" [href]="p.baseUrl" [title]="p.baseUrl" target="_blank" rel="noopener">{{ p.baseUrl }}</a></td>
                    <td>
                      @if (p.teamName) { <div class="small nowrap">{{ p.teamName }}</div><div class="cell-sub nowrap">Lead · {{ p.leadName }}</div> }
                      @else { <span class="pill warning"><span class="dot"></span>No team</span> }
                    </td>
                    <td>
                      <div class="mono small">{{ p.testUsername || '—' }}</div>
                      <div class="row" style="margin-top:4px;gap:6px">
                        @if (p.hasPassword) { <span class="pill success"><span class="dot"></span>Configured</span> }
                        @else { <span class="pill"><span class="dot"></span>Not set</span> }
                        @if (p.authStateExists) { <span class="pill info" title="{{ p.effectiveAuthStatePath }}"><span class="dot"></span>Session saved</span> }
                      </div>
                    </td>
                    <td class="tnum"><a routerLink="/modules" [queryParams]="{ project: p.projectId }">{{ p.moduleCount }}</a></td>
                    <td class="tnum">{{ p.ticketCount }}</td>
                    <td>
                      @if (p.isActive) { <span class="pill success"><span class="dot"></span>Active</span> }
                      @else { <span class="pill"><span class="dot"></span>Inactive</span> }
                    </td>
                    <td class="actions">
                      <button class="btn btn-ghost btn-icon btn-sm" (click)="openEdit(p)" title="Edit project" aria-label="Edit project"><app-icon name="pencil" /></button>
                      <button class="btn btn-ghost btn-icon btn-sm" (click)="remove(p)" title="Delete project" aria-label="Delete project"><app-icon name="trash" /></button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </div>
    </div>

    <app-drawer [open]="drawerOpen()" [width]="600" [title]="editing() ? 'Edit ' + editing()!.projectName : 'New project'"
                subtitle="Projects connect HRMS pages to modules, BRDs, teams and the Playwright test login." (closed)="close()">
      <form [formGroup]="form" (ngSubmit)="save()" id="projectForm" class="stack lg">
        <section class="form-section">
          <div class="form-section-head"><h3>General</h3><p>How the HRMS identifies itself when it reports issues.</p></div>
          <div class="grid-2">
            <div class="field">
              <label class="label" for="p-code">Project code</label>
              <input id="p-code" class="input mono" formControlName="projectCode" placeholder="e.g. HRMS" autocomplete="off" [class.invalid]="bad('projectCode')" />
              @if (bad('projectCode')) { <span class="field-error">Letters, digits, '-' or '_' (max 50).</span> }
              @else { <span class="hint">Sent by the HRMS widget as <span class="mono">projectCode</span>.</span> }
            </div>
            <div class="field">
              <label class="label" for="p-name">Project name</label>
              <input id="p-name" class="input" formControlName="projectName" [class.invalid]="bad('projectName')" />
              @if (bad('projectName')) { <span class="field-error">Project name is required.</span> }
            </div>
          </div>
          <div class="field" style="margin-top:14px">
            <label class="label" for="p-url">Base URL</label>
            <input id="p-url" class="input mono" formControlName="baseUrl" placeholder="https://hrms.company.com" [class.invalid]="bad('baseUrl')" />
            @if (bad('baseUrl')) { <span class="field-error">Enter an absolute http(s) URL.</span> }
            @else { <span class="hint">Playwright resolves relative routes against this URL.</span> }
          </div>
          <div class="grid-2" style="margin-top:14px">
            <div class="field">
              <label class="label" for="p-team">Team</label>
              <select id="p-team" class="select" formControlName="teamId">
                <option [ngValue]="null">No team assigned</option>
                @for (t of teams(); track t.teamId) { <option [ngValue]="t.teamId">{{ t.teamName }}</option> }
              </select>
              @if (teams().length === 0) { <span class="hint"><a routerLink="/teams" [queryParams]="{ new: 1 }">Create a team</a> to receive emails.</span> }
            </div>
            <div class="field">
              <span class="label">Status</span>
              <label class="switch" style="height:36px"><input type="checkbox" formControlName="isActive" /><span class="track"></span>{{ form.controls.isActive.value ? 'Active — accepting issues' : 'Inactive' }}</label>
            </div>
          </div>
        </section>

        <section class="form-section">
          <div class="form-section-head"><h3>HRMS test login</h3><p>Used only by the Playwright runner to sign in before reproducing read-only bugs.</p></div>
          <div class="field">
            <label class="label" for="p-login">Login URL <span class="opt">(optional)</span></label>
            <input id="p-login" class="input mono" formControlName="loginUrl" placeholder="https://hrms.company.com/login" [class.invalid]="bad('loginUrl')" />
            @if (bad('loginUrl')) { <span class="field-error">Enter an absolute http(s) URL.</span> }
          </div>
          <div class="grid-2" style="margin-top:14px">
            <div class="field">
              <label class="label" for="p-user">Test username</label>
              <input id="p-user" class="input" formControlName="testUsername" autocomplete="off" />
            </div>
            <div class="field">
              <label class="label" for="p-pass">Test password</label>
              <div class="input-wrap">
                <input id="p-pass" class="input" [type]="showPassword() ? 'text' : 'password'" formControlName="testPassword" autocomplete="new-password"
                       [placeholder]="editing()?.hasPassword ? '•••••••• (unchanged)' : ''" />
                <button type="button" class="btn btn-ghost btn-icon btn-sm input-action" (click)="showPassword.set(!showPassword())"
                        [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'"><app-icon [name]="showPassword() ? 'eyeOff' : 'eye'" /></button>
              </div>
            </div>
          </div>
          <div class="callout info" style="margin-top:14px">
            <app-icon name="lock" class="callout-icon" />
            <div><p>The password is stored for automated test login only and is never shown again in lists. {{ editing()?.hasPassword ? 'Leave it blank to keep the current password.' : '' }}</p></div>
          </div>
          @if (editing()?.hasPassword) {
            <label class="check" style="margin-top:12px"><input type="checkbox" formControlName="clearPassword" /> Remove the stored password</label>
          }
        </section>

        <section class="form-section">
          <div class="form-section-head"><h3>Advanced</h3><p>Where the authenticated browser session is cached between runs.</p></div>
          <div class="field">
            <label class="label" for="p-auth">Auth storage-state path <span class="opt">(optional)</span></label>
            <input id="p-auth" class="input mono" formControlName="authStorageStatePath" [placeholder]="'auth/' + (form.controls.projectCode.value || 'CODE').toUpperCase() + '-auth.json'" />
            <span class="hint">Relative to the API folder. Defaults to <span class="mono">auth/{{ (form.controls.projectCode.value || 'CODE').toUpperCase() }}-auth.json</span>.</span>
          </div>
        </section>
      </form>
      <ng-container drawer-footer>
        <button type="button" class="btn btn-secondary" (click)="close()">Cancel</button>
        <button type="submit" form="projectForm" class="btn btn-primary" [disabled]="saving()">
          @if (saving()) { <span class="spinner"></span> } {{ editing() ? 'Save changes' : 'Create project' }}
        </button>
      </ng-container>
    </app-drawer>
  `,
  styles: [`
    .guide { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); margin-bottom: 16px; overflow: hidden; }
    .guide-step { display: flex; align-items: center; gap: 12px; padding: 14px 16px; color: var(--ink); text-decoration: none; border-right: 1px solid var(--border); transition: background .14s; }
    .guide-step:last-child { border-right: 0; }
    .guide-step:hover { background: var(--surface-hover); text-decoration: none; }
    .guide-num { width: 24px; height: 24px; border-radius: 50%; display: grid; place-items: center; font: 600 12px var(--font); background: var(--subtle); border: 1px solid var(--border); color: var(--ink-2); flex: none; }
    .done .guide-num { background: var(--success); border-color: var(--success); color: var(--on-accent); }
    .name { min-width: 180px; max-width: 280px; }
    @media (max-width: 900px) { .guide { grid-template-columns: 1fr; } .guide-step { border-right: 0; border-bottom: 1px solid var(--border); } }
  `]
})
export class ProjectsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(FormBuilder);
  protected readonly status = inject(SetupStatusService);

  protected readonly projects = signal<Project[]>([]);
  protected readonly teams = signal<Team[]>([]);
  protected readonly loading = signal(true);
  protected readonly drawerOpen = signal(false);
  protected readonly editing = signal<Project | null>(null);
  protected readonly saving = signal(false);
  protected readonly submitted = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly activeCount = computed(() => this.projects().filter(p => p.isActive).length);
  protected readonly hints = ['Who receives bug & change emails', 'Base URL and test login', 'Upload BRD/PRD per module'];

  protected readonly form = this.fb.nonNullable.group({
    projectCode: ['', [Validators.required, Validators.maxLength(50), Validators.pattern(/^[A-Za-z0-9_-]+$/)]],
    projectName: ['', [Validators.required, Validators.maxLength(200)]],
    baseUrl: ['', [Validators.required, Validators.pattern(URL_PATTERN)]],
    teamId: this.fb.control<number | null>(null),
    isActive: [true],
    loginUrl: ['', [Validators.pattern(URL_PATTERN)]],
    testUsername: [''],
    testPassword: [''],
    clearPassword: [false],
    authStorageStatePath: ['']
  });

  constructor() {
    usePage({ section: 'Setup', title: 'Project Master', action: { label: 'New project', icon: 'plus', run: () => this.openCreate() } });
    void this.load();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('new')) this.openCreate();
  }

  private async load(): Promise<void> {
    try {
      const [projects, teams] = await Promise.all([this.api.projects(), this.api.teams()]);
      this.projects.set(projects);
      this.teams.set(teams);
    } catch (e) {
      this.toast.error('Could not load projects', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected bad(name: 'projectCode' | 'projectName' | 'baseUrl' | 'loginUrl'): boolean {
    const c = this.form.controls[name];
    return c.invalid && (c.touched || this.submitted());
  }

  protected openCreate(): void {
    this.editing.set(null);
    this.submitted.set(false);
    this.showPassword.set(false);
    this.form.reset({ projectCode: '', projectName: '', baseUrl: '', teamId: this.teams().length === 1 ? this.teams()[0]!.teamId : null,
      isActive: true, loginUrl: '', testUsername: '', testPassword: '', clearPassword: false, authStorageStatePath: '' });
    this.form.controls.projectCode.enable();
    this.drawerOpen.set(true);
  }

  protected openEdit(p: Project): void {
    this.editing.set(p);
    this.submitted.set(false);
    this.showPassword.set(false);
    this.form.reset({ projectCode: p.projectCode, projectName: p.projectName, baseUrl: p.baseUrl, teamId: p.teamId, isActive: p.isActive,
      loginUrl: p.loginUrl ?? '', testUsername: p.testUsername ?? '', testPassword: '', clearPassword: false, authStorageStatePath: p.authStorageStatePath ?? '' });
    this.drawerOpen.set(true);
  }

  protected close(): void { this.drawerOpen.set(false); }

  protected async save(): Promise<void> {
    this.submitted.set(true);
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const body: ProjectUpsert = {
      projectCode: v.projectCode.trim().toUpperCase(), projectName: v.projectName.trim(), baseUrl: v.baseUrl.trim(),
      loginUrl: v.loginUrl.trim() || null, testUsername: v.testUsername.trim() || null, testPassword: v.testPassword || null,
      clearPassword: v.clearPassword, authStorageStatePath: v.authStorageStatePath.trim() || null, teamId: v.teamId, isActive: v.isActive
    };
    this.saving.set(true);
    try {
      const editing = this.editing();
      if (editing) {
        await this.api.updateProject(editing.projectId, body);
        this.toast.success('Project updated', `${body.projectCode} saved.`);
      } else {
        await this.api.createProject(body);
        this.toast.success('Project created', `${body.projectCode} is ready. Next, add its modules and BRDs.`);
      }
      this.drawerOpen.set(false);
      await Promise.all([this.load(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not save project', e);
    } finally {
      this.saving.set(false);
    }
  }

  protected async remove(p: Project): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Delete ${p.projectCode}?`,
      message: `This permanently deletes ${p.projectName} with its ${p.moduleCount} module(s), indexed BRD chunks and ${p.ticketCount} ticket(s). This cannot be undone.`,
      confirmLabel: 'Delete project', danger: true
    });
    if (!ok) return;
    try {
      await this.api.deleteProject(p.projectId);
      this.toast.success('Project deleted', p.projectCode);
      await Promise.all([this.load(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not delete project', e);
    }
  }
}
