import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { Project, Team, TeamMember } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { initials } from '../../core/ticket-meta';
import { ToastService } from '../../core/toast.service';
import { DrawerComponent } from '../../shared/drawer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';

const ROLES = ['Developer', 'QA Engineer', 'Tech Lead', 'Business Analyst', 'DevOps'];

@Component({
  selector: 'app-teams-page',
  imports: [ReactiveFormsModule, RouterLink, DrawerComponent, EmptyStateComponent, IconComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Teams & Leads</h1>
        <p>Teams receive reproduced bugs; the Team Lead receives change requests and escalations. Teams are named after their lead by default.</p>
      </div>

      @if (loading()) {
        <div class="card"><app-skeleton [rows]="3" /></div>
      } @else if (teams().length === 0) {
        <div class="card">
          <app-empty-state icon="users" title="Create your first team"
            description="Add a Team Lead (for change requests and escalations) and the developers & QA engineers who should receive reproduced bugs.">
            <button class="btn btn-primary" (click)="openCreate()"><app-icon name="plus" /> New team</button>
          </app-empty-state>
        </div>
      } @else {
        <div class="grid-2">
          @for (t of teams(); track t.teamId) {
            <article class="card team fade-in">
              <div class="card-header">
                <div class="row grow" style="gap:12px">
                  <div class="avatar lead">{{ initials(t.leadName) }}</div>
                  <div class="grow" style="min-width:0">
                    <div class="card-title truncate">{{ t.teamName }}</div>
                    <div class="card-subtitle truncate">Lead · {{ t.leadName }} · <span class="mono">{{ t.leadEmail }}</span></div>
                  </div>
                </div>
                <button class="btn btn-ghost btn-icon btn-sm" (click)="openEdit(t)" aria-label="Edit team"><app-icon name="pencil" /></button>
                <button class="btn btn-ghost btn-icon btn-sm" (click)="remove(t)" aria-label="Delete team"><app-icon name="trash" /></button>
              </div>
              <div class="card-body">
                @if (t.members.length === 0) {
                  <div class="row muted small" style="justify-content:space-between">
                    <span>No members yet — bug emails need recipients.</span>
                    <button class="btn btn-secondary btn-sm" (click)="openEdit(t)"><app-icon name="userPlus" [size]="14" /> Add members</button>
                  </div>
                } @else {
                  <ul class="members">
                    @for (m of t.members; track m.memberId) {
                      <li><div class="avatar">{{ initials(m.memberName) }}</div>
                        <div class="grow" style="min-width:0"><div class="small strong truncate">{{ m.memberName }}</div><div class="xs muted mono truncate">{{ m.email }}</div></div>
                        <span class="pill">{{ m.role }}</span></li>
                    }
                  </ul>
                }
              </div>
              <div class="card-footer row wrap small">
                <span class="muted">Projects</span>
                @for (p of projectsFor(t.teamId); track p.projectId) { <span class="code-chip">{{ p.projectCode }}</span> }
                @empty { <a routerLink="/projects" class="small">Assign in Project Master →</a> }
              </div>
            </article>
          }
        </div>
      }
    </div>

    <app-drawer [open]="drawerOpen()" [title]="editing() ? editing()!.teamName : 'New team'"
                [subtitle]="editing() ? 'Update the lead and manage who receives bug emails.' : 'Create the team, then add members.'" (closed)="close()">
      <form [formGroup]="teamForm" (ngSubmit)="saveTeam()" id="teamForm">
        <section class="form-section">
          <div class="form-section-head"><h3>Team Lead</h3><p>Receives change requests and escalations.</p></div>
          <div class="grid-2">
            <div class="field">
              <label class="label" for="t-lead">Lead name</label>
              <input id="t-lead" class="input" formControlName="leadName" [class.invalid]="bad('leadName')" />
              @if (bad('leadName')) { <span class="field-error">Lead name is required.</span> }
            </div>
            <div class="field">
              <label class="label" for="t-email">Lead email</label>
              <input id="t-email" class="input" type="email" formControlName="leadEmail" [class.invalid]="bad('leadEmail')" />
              @if (bad('leadEmail')) { <span class="field-error">Enter a valid email.</span> }
            </div>
          </div>
          <div class="field" style="margin-top:14px">
            <label class="label" for="t-name">Team name <span class="opt">(optional)</span></label>
            <input id="t-name" class="input" formControlName="teamName" [placeholder]="autoName()" />
            <span class="hint">Leave blank to use “{{ autoName() }}”.</span>
          </div>
        </section>
      </form>

      @if (editing(); as team) {
        <section class="form-section">
          <div class="form-section-head row between">
            <div><h3>Members <span class="count-badge">{{ team.members.length }}</span></h3><p>All members receive reproduced bug emails with evidence.</p></div>
          </div>
          <ul class="members" style="margin-bottom:14px">
            @for (m of team.members; track m.memberId) {
              <li><div class="avatar">{{ initials(m.memberName) }}</div>
                <div class="grow" style="min-width:0"><div class="small strong truncate">{{ m.memberName }}</div><div class="xs muted mono truncate">{{ m.email }}</div></div>
                <span class="pill">{{ m.role }}</span>
                <button class="btn btn-ghost btn-icon btn-sm" (click)="removeMember(team, m)" aria-label="Remove member"><app-icon name="x" [size]="14" /></button></li>
            } @empty { <li class="muted small" style="justify-content:center;padding:14px">No members yet.</li> }
          </ul>
          <form [formGroup]="memberForm" (ngSubmit)="addMember(team)" class="add-member">
            <input class="input" formControlName="memberName" placeholder="Full name" aria-label="Member name" />
            <input class="input" type="email" formControlName="email" placeholder="email@company.com" aria-label="Member email" />
            <select class="select" formControlName="role" aria-label="Role">@for (r of roles; track r) { <option [value]="r">{{ r }}</option> }</select>
            <button class="btn btn-secondary" type="submit" [disabled]="memberForm.invalid || addingMember()">
              @if (addingMember()) { <span class="spinner"></span> } @else { <app-icon name="plus" /> } Add
            </button>
          </form>
        </section>
      }

      <ng-container drawer-footer>
        <button type="button" class="btn btn-secondary" (click)="close()">{{ editing() ? 'Done' : 'Cancel' }}</button>
        <button type="submit" form="teamForm" class="btn btn-primary" [disabled]="saving()">
          @if (saving()) { <span class="spinner"></span> } {{ editing() ? 'Save team' : 'Create team' }}
        </button>
      </ng-container>
    </app-drawer>
  `,
  styles: [`
    .team { display: flex; flex-direction: column; }
    .team .card-body { flex: 1 1 auto; }
    .avatar.lead { width: 34px; height: 34px; background: var(--accent-gradient); color: var(--on-accent); border: 0; font-size: 12px; }
    .members { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; border: 1px solid var(--border); border-radius: var(--r-sm); }
    .members li { display: flex; align-items: center; gap: 10px; padding: 9px 12px; border-bottom: 1px solid var(--border); }
    .members li:last-child { border-bottom: 0; }
    .card-body .members { border: 0; }
    .card-body .members li { padding: 8px 0; }
    .add-member { display: grid; grid-template-columns: 1.1fr 1.3fr 1fr auto; gap: 8px; }
    @media (max-width: 640px) { .add-member { grid-template-columns: 1fr; } }
  `]
})
export class TeamsPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly status = inject(SetupStatusService);
  private readonly fb = inject(FormBuilder);

  protected readonly roles = ROLES;
  protected readonly initials = initials;
  protected readonly teams = signal<Team[]>([]);
  protected readonly projects = signal<Project[]>([]);
  protected readonly loading = signal(true);
  protected readonly drawerOpen = signal(false);
  protected readonly editing = signal<Team | null>(null);
  protected readonly saving = signal(false);
  protected readonly addingMember = signal(false);
  protected readonly submitted = signal(false);
  private readonly leadName = signal('');
  protected readonly autoName = computed(() => `Team - ${this.leadName().trim() || 'Lead name'}`);

  protected readonly teamForm = this.fb.nonNullable.group({
    leadName: ['', [Validators.required, Validators.maxLength(150)]],
    leadEmail: ['', [Validators.required, Validators.email, Validators.maxLength(255)]],
    teamName: ['', [Validators.maxLength(150)]]
  });
  protected readonly memberForm = this.fb.nonNullable.group({
    memberName: ['', [Validators.required, Validators.maxLength(150)]],
    email: ['', [Validators.required, Validators.email]],
    role: ['Developer']
  });

  constructor() {
    usePage({ section: 'Setup', title: 'Teams & Leads', action: { label: 'New team', icon: 'plus', run: () => this.openCreate() } });
    this.teamForm.controls.leadName.valueChanges.subscribe(v => this.leadName.set(v));
    void this.load();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('new')) this.openCreate();
  }

  private async load(): Promise<void> {
    try {
      const [teams, projects] = await Promise.all([this.api.teams(), this.api.projects()]);
      this.teams.set(teams);
      this.projects.set(projects);
      const current = this.editing();
      if (current) this.editing.set(teams.find(t => t.teamId === current.teamId) ?? null);
    } catch (e) {
      this.toast.error('Could not load teams', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected projectsFor(teamId: number): Project[] { return this.projects().filter(p => p.teamId === teamId); }

  protected bad(name: 'leadName' | 'leadEmail'): boolean {
    const c = this.teamForm.controls[name];
    return c.invalid && (c.touched || this.submitted());
  }

  protected openCreate(): void {
    this.editing.set(null);
    this.submitted.set(false);
    this.teamForm.reset({ leadName: '', leadEmail: '', teamName: '' });
    this.memberForm.reset({ memberName: '', email: '', role: 'Developer' });
    this.drawerOpen.set(true);
  }

  protected openEdit(t: Team): void {
    this.editing.set(t);
    this.submitted.set(false);
    const auto = `Team - ${t.leadName}`;
    this.teamForm.reset({ leadName: t.leadName, leadEmail: t.leadEmail, teamName: t.teamName === auto ? '' : t.teamName });
    this.memberForm.reset({ memberName: '', email: '', role: 'Developer' });
    this.drawerOpen.set(true);
  }

  protected close(): void { this.drawerOpen.set(false); }

  protected async saveTeam(): Promise<void> {
    this.submitted.set(true);
    this.teamForm.markAllAsTouched();
    if (this.teamForm.invalid) return;
    const v = this.teamForm.getRawValue();
    const body = { leadName: v.leadName.trim(), leadEmail: v.leadEmail.trim(), teamName: v.teamName.trim() || null };
    this.saving.set(true);
    try {
      const editing = this.editing();
      if (editing) {
        await this.api.updateTeam(editing.teamId, body);
        this.toast.success('Team saved');
      } else {
        const created = await this.api.createTeam(body);
        this.editing.set(created);
        this.toast.success('Team created', 'Now add the developers and QA engineers.');
      }
      await Promise.all([this.load(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not save team', e);
    } finally {
      this.saving.set(false);
    }
  }

  protected async addMember(team: Team): Promise<void> {
    if (this.memberForm.invalid) return;
    const v = this.memberForm.getRawValue();
    this.addingMember.set(true);
    try {
      await this.api.addMember(team.teamId, { memberName: v.memberName.trim(), email: v.email.trim(), role: v.role });
      this.memberForm.reset({ memberName: '', email: '', role: v.role });
      this.toast.success('Member added', `${v.memberName} will receive bug emails.`);
      await this.load();
    } catch (e) {
      this.toast.error('Could not add member', e);
    } finally {
      this.addingMember.set(false);
    }
  }

  protected async removeMember(team: Team, m: TeamMember): Promise<void> {
    try {
      await this.api.removeMember(team.teamId, m.memberId);
      this.toast.success('Member removed', m.memberName);
      await this.load();
    } catch (e) {
      this.toast.error('Could not remove member', e);
    }
  }

  protected async remove(t: Team): Promise<void> {
    const assigned = this.projectsFor(t.teamId).length;
    const ok = await this.confirm.ask({
      title: `Delete ${t.teamName}?`,
      message: `Its ${t.members.length} member(s) will be removed${assigned ? ` and ${assigned} project(s) will be left without a team` : ''}.`,
      confirmLabel: 'Delete team', danger: true
    });
    if (!ok) return;
    try {
      await this.api.deleteTeam(t.teamId);
      this.toast.success('Team deleted', t.teamName);
      await Promise.all([this.load(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not delete team', e);
    }
  }
}
