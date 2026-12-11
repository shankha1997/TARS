import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { TicketDetail } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { CurlViewerComponent } from '../../shared/curl-viewer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { LightboxComponent } from '../../shared/lightbox.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { StatusBadgeComponent } from '../../shared/status-badge.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';

/** Focused page linked from developer emails for write/destructive bugs. */
@Component({
  selector: 'app-dev-verify-page',
  imports: [ReactiveFormsModule, RouterLink, CurlViewerComponent, EmptyStateComponent, IconComponent, LightboxComponent, SkeletonComponent, StatusBadgeComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="bar">
      <a routerLink="/tickets" class="brand"><img class="logo" src="tars-logo.svg" width="28" height="28" alt="" /> TARS</a>
      <span class="muted small">Developer fix confirmation</span>
    </header>

    <main class="page-wrap">
      @if (loading()) {
        <div class="card"><app-skeleton [rows]="5" /></div>
      } @else if (!detail()) {
        <div class="card">
          <app-empty-state icon="search" [title]="'Ticket ' + ticketCode() + ' not found'" description="Check the link in your email, or open the ticket list.">
            <a class="btn btn-secondary" routerLink="/tickets">Open tickets</a>
          </app-empty-state>
        </div>
      } @else if (detail(); as d) {
        <div class="card fade-in">
          <div class="card-body stack lg" style="padding:22px 24px">
            <div class="row between wrap">
              <div class="row" style="gap:8px"><span class="code-chip">{{ d.ticket.ticketCode }}</span><app-status-badge [value]="d.ticket.status" />
                @if (d.ticket.actionType) { <app-status-badge kind="triage" [value]="d.ticket.actionType" /> }</div>
              <span class="xs muted">Reported {{ d.ticket.createdAt | timeAgo }}</span>
            </div>
            <div>
              <h1>{{ d.ticket.description }}</h1>
              <p class="small muted" style="margin-top:6px">{{ d.projectCode }} · {{ d.ticket.moduleName || 'Unmatched module' }} · <span class="mono">{{ d.ticket.routePath }}</span> · {{ d.ticket.reporterEmail || 'anonymous' }}</p>
            </div>
            @if (d.ticket.violatedBrdRule) {
              <div class="callout warning"><app-icon name="fileText" class="callout-icon" /><div><h4>Violated BRD rule</h4><p style="color:var(--ink)">{{ d.ticket.violatedBrdRule }}</p></div></div>
            }
            <div>
              <div class="section-label" style="margin-bottom:8px">Failing API call</div>
              <app-curl-viewer [curl]="d.ticket.capturedCurl" [status]="d.capturedHttpStatus" [preview]="d.ticket.responsePreview" emptyText="The HRMS did not attach an API call for this issue." />
            </div>
            @if (d.userScreenshotUrl) {
              <div><div class="section-label" style="margin-bottom:8px">Reporter screenshot</div>
                <img class="thumb" style="max-width:420px" [src]="d.userScreenshotUrl" alt="Reporter screenshot" (click)="zoom.set(d.userScreenshotUrl)" /></div>
            }
          </div>

          <div class="confirm">
            @if (done() && closedNotBug()) {
              <div class="callout success"><app-icon name="checkCircle" class="callout-icon" />
                <div><h4>Thanks — the ticket is closed as not a code bug</h4><p>Your note is on the ticket{{ reporterEmailed() ? ' and the reporter was emailed' : '; this report has no reporter email' }}. No retest or confirmation is needed.</p></div>
              </div>
            } @else if (done()) {
              <div class="callout success"><app-icon name="checkCircle" class="callout-icon" />
                @if (reporterEmailed()) {
                  <div><h4>Thanks — the reporter has been asked to confirm</h4><p>They received a 2-click email: “Yes, it works” closes the ticket, “Still broken” escalates it to the Team Lead.</p></div>
                } @else {
                  <div><h4>Thanks — your fix is recorded</h4><p>This report has no reporter email, so support will ask the reporter and record their answer on the ticket page. “Yes, it works” closes the ticket, “Still broken” escalates it to the Team Lead.</p></div>
                }
              </div>
            } @else if (locked()) {
              <div class="callout info"><app-icon name="info" class="callout-icon" />
                <div><h4>{{ lockedTitle() }}</h4><p>This ticket is {{ d.ticket.status }}{{ d.ticket.status === 'PendingUserConfirm' ? ' — waiting for the reporter to confirm' : '' }}. {{ d.ticket.devFixNote ? 'Last note — ' + d.ticket.devFixNote : '' }}</p></div></div>
            } @else {
              <form [formGroup]="form" (ngSubmit)="submit(d)" class="stack">
                <div>
                  <h2>Your outcome</h2>
                  <p class="small muted" style="margin-top:2px">Your note is shared with the reporter and stored on the ticket.</p>
                </div>
                <div class="grid-2">
                  <div class="field">
                    <label class="label" for="dv-email">Your email</label>
                    <input id="dv-email" class="input" type="email" formControlName="devEmail" list="dv-members" [class.invalid]="bad('devEmail')" />
                    <datalist id="dv-members">@for (m of d.team?.members ?? []; track m.memberId) { <option [value]="m.email">{{ m.memberName }}</option> }</datalist>
                    @if (bad('devEmail')) { <span class="field-error">Enter a valid email.</span> }
                  </div>
                </div>
                <fieldset class="outcomes">
                  <legend class="label">Outcome</legend>
                  @if (writeTrack()) {
                    <label class="outcome" [class.on]="form.controls.outcome.value === 'fixed'">
                      <input type="radio" formControlName="outcome" value="fixed" />
                      <span><span class="strong small">Fixed — ask the reporter to confirm</span><span class="xs muted">You changed code or data; the reporter checks it with one click.</span></span>
                    </label>
                  }
                  <label class="outcome" [class.on]="form.controls.outcome.value === 'notBug'">
                    <input type="radio" formControlName="outcome" value="notBug" />
                    <span><span class="strong small">Not a code bug — close the ticket</span><span class="xs muted">Access, setup, master data or usage; nothing to fix in the application.</span></span>
                  </label>
                  @if (bad('outcome')) { <span class="field-error">Choose an outcome.</span> }
                </fieldset>
                <div class="field">
                  <label class="label" for="dv-note">{{ form.controls.outcome.value === 'notBug' ? 'Why it is not a code bug' : 'One-line fix note' }}</label>
                  <input id="dv-note" class="input" formControlName="fixNote" maxlength="300" [placeholder]="form.controls.outcome.value === 'notBug' ? 'e.g. The user has no access to the Territory Requisition page' : 'What changed, and where?'" [class.invalid]="bad('fixNote')" />
                  <span class="row between"><span [class]="bad('fixNote') ? 'field-error' : 'hint'">Required · 5–300 characters</span><span class="xs muted tnum">{{ form.controls.fixNote.value.length }}/300</span></span>
                </div>
                <div class="row" style="justify-content:flex-end">
                  <button class="btn btn-primary" type="submit" [disabled]="saving() || !form.controls.outcome.value">
                    @if (saving()) { <span class="spinner"></span> } @else { <app-icon name="send" /> } {{ form.controls.outcome.value === 'notBug' ? 'Close ticket & notify reporter' : 'Submit & notify reporter' }}
                  </button>
                </div>
              </form>
            }
          </div>
        </div>
      }
    </main>
    <app-lightbox [src]="zoom()" caption="Reporter screenshot" (closed)="zoom.set(null)" />
  `,
  styles: [`
    :host { display: block; min-height: 100vh; background: var(--canvas); }
    .bar { height: 60px; display: flex; align-items: center; justify-content: space-between; padding: 0 24px; background: var(--surface); border-bottom: 1px solid var(--border); }
    .brand { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 16px; letter-spacing: -0.02em; color: var(--ink); text-decoration: none; }
    .logo { width: 28px; height: 28px; flex: none; }
    .page-wrap { max-width: 820px; margin: 0 auto; padding: 32px 20px 64px; }
    h1 { font-size: 18px; font-weight: 600; line-height: 1.4; white-space: pre-wrap; }
    h2 { font-size: 15px; font-weight: 600; }
    .outcomes { border: 0; padding: 0; margin: 0; display: flex; flex-direction: column; gap: 8px; }
    .outcome { display: flex; gap: 10px; align-items: flex-start; padding: 10px 12px; border: 1px solid var(--border); border-radius: var(--r-md); background: var(--surface); cursor: pointer; }
    .outcome > span { display: flex; flex-direction: column; gap: 2px; }
    .outcome.on { border-color: var(--accent-border); background: var(--accent-softer); }
    .outcome input { margin-top: 3px; accent-color: var(--accent); }
    .confirm { border-top: 1px solid var(--border); padding: 20px 24px 22px; background: var(--surface-hover); border-radius: 0 0 var(--r-md) var(--r-md); }
  `]
})
export class DevVerifyPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder);

  readonly ticketCode = input.required<string>();
  protected readonly detail = signal<TicketDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly done = signal(false);
  protected readonly submitted = signal(false);
  protected readonly zoom = signal<string | null>(null);
  protected readonly reporterEmailed = signal(true);
  /** Same guard as the API (spec write-bug-confirmation-order AC-2): a fix is confirmed only while the ticket waits for one. */
  protected readonly closedNotBug = signal(false);
  /** The page acts only while the ticket waits for a developer (spec write-bug-confirmation-order AC-2, dev-not-a-bug.md).
   *  Read-track tickets can only be closed as not a code bug: their fixes are confirmed by an automatic retest. */
  protected readonly locked = computed(() => {
    const t = this.detail()?.ticket;
    return !t || !['AwaitingFix', 'NeedsMoreInfo', 'Escalated'].includes(t.status);
  });
  protected readonly writeTrack = computed(() => this.detail()?.ticket.actionType === 'WriteDestructive');
  protected readonly lockedTitle = computed(() => {
    const s = this.detail()?.ticket.status ?? '';
    return s === 'PendingUserConfirm' ? 'Fix already confirmed' : ['Closed', 'NoIssueFound', 'WontFix', 'ExpectedBehaviorClosed', 'ChangeRequestRouted', 'SupportToolIssue'].includes(s)
      ? 'No confirmation needed' : 'Not waiting for a fix yet';
  });

  protected readonly form = this.fb.nonNullable.group({
    devEmail: ['', [Validators.required, Validators.email]],
    outcome: ['' as '' | 'fixed' | 'notBug', Validators.required],
    fixNote: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(300)]]
  });

  constructor() {
    effect(() => { this.ticketCode(); void this.load(); });
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try { this.detail.set(await this.api.ticket(this.ticketCode())); }
    catch { this.detail.set(null); }
    finally { this.loading.set(false); }
  }

  protected bad(name: 'devEmail' | 'fixNote' | 'outcome'): boolean {
    const c = this.form.controls[name];
    return c.invalid && (c.touched || this.submitted());
  }

  protected async submit(d: TicketDetail): Promise<void> {
    this.submitted.set(true);
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    this.saving.set(true);
    try {
      const notBug = v.outcome === 'notBug';
      const r = await this.api.devConfirm(d.ticket.ticketCode, { devEmail: v.devEmail.trim(), isFixed: !notBug, outcome: v.outcome || undefined, fixNote: v.fixNote.trim() });
      this.reporterEmailed.set(r.reporterEmailed !== false);
      this.closedNotBug.set(notBug);
      this.done.set(true);
      this.toast.success(notBug ? 'Ticket closed' : 'Fix confirmed',
        notBug ? `${d.ticket.ticketCode} was closed as not a code bug.` : `${d.ticket.ticketCode} is now awaiting the reporter.`);
      await this.load();
    } catch (e) {
      this.toast.error('Could not submit confirmation', e);
    } finally {
      this.saving.set(false);
    }
  }
}
