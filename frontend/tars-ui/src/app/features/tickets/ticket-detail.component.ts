import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { JourneyEvent, TicketDetail } from '../../core/models';
import { PageService } from '../../core/page.service';
import { IN_FLIGHT_STATUSES, initials } from '../../core/ticket-meta';
import { ToastService } from '../../core/toast.service';
import { CurlViewerComponent } from '../../shared/curl-viewer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { LightboxComponent } from '../../shared/lightbox.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { HttpBadgeComponent, StatusBadgeComponent } from '../../shared/status-badge.component';
import { FullDatePipe, TimeAgoPipe } from '../../shared/time-ago.pipe';
import { LifecycleStepperComponent } from './lifecycle-stepper.component';

@Component({
  selector: 'app-ticket-detail',
  imports: [RouterLink, CurlViewerComponent, EmptyStateComponent, IconComponent, LightboxComponent, SkeletonComponent,
    StatusBadgeComponent, HttpBadgeComponent, TimeAgoPipe, FullDatePipe, LifecycleStepperComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <a routerLink="/tickets" class="small row back"><app-icon name="arrowLeft" [size]="14" /> All tickets</a>

      @if (loading() && !detail()) {
        <div class="card" style="margin-top:14px"><app-skeleton [rows]="6" /></div>
      } @else if (notFound()) {
        <div class="card" style="margin-top:14px">
          <app-empty-state icon="search" [title]="'Ticket ' + ticketCode() + ' not found'" description="It may have been deleted together with its project.">
            <a class="btn btn-secondary" routerLink="/tickets">Back to tickets</a>
          </app-empty-state>
        </div>
      } @else if (detail(); as d) {
        <header class="head fade-in">
          <div class="row wrap" style="gap:8px">
            <span class="code-chip lg">{{ d.ticket.ticketCode }}</span>
            <app-status-badge [value]="d.ticket.status" />
            <app-status-badge kind="triage" [value]="d.ticket.triageType" />
            @if (d.ticket.triageType === 'Bug') { <app-status-badge kind="triage" [value]="d.ticket.actionType" /> }
            @if (inFlight()) { <span class="xs muted row" style="gap:4px"><span class="spinner" style="width:10px;height:10px"></span> live</span> }
          </div>
          <h1>{{ headline() }}</h1>
          <p class="small muted">Reported {{ d.ticket.createdAt | timeAgo }} by {{ d.ticket.reporterEmail || 'an anonymous user' }} · {{ d.projectCode }} / {{ d.ticket.moduleName || 'unmatched module' }}</p>
        </header>

        <div class="card" style="padding:18px 20px;margin-bottom:20px">
          <app-lifecycle-stepper [ticket]="d.ticket" />
        </div>

        <div class="detail-layout">
          <div class="stack lg">
            <section class="card">
              <div class="card-header"><div class="card-title">Reporter description</div><span class="xs muted">{{ d.ticket.reporterRole || 'Role not provided' }}</span></div>
              <div class="card-body stack">
                <p class="desc">{{ d.ticket.description }}</p>
                @if (d.ticket.pageUrl) { <a class="mono small truncate" [href]="d.ticket.pageUrl" target="_blank" rel="noopener"><app-icon name="external" [size]="12" /> {{ d.ticket.pageUrl }}</a> }
              </div>
            </section>

            @if (d.ticket.violatedBrdRule) {
              <section class="callout warning">
                <app-icon name="fileText" class="callout-icon" />
                <div><h4>{{ d.ticket.triageType === 'Bug' ? 'Violated BRD rule' : 'Relevant BRD rule' }}</h4><p class="rule">{{ d.ticket.violatedBrdRule }}</p></div>
              </section>
            }
            @if (d.ticket.userExplanation) {
              <section class="callout info">
                <app-icon name="sparkles" class="callout-icon" />
                <div><h4>Agent explanation sent to reporter</h4><p>{{ d.ticket.userExplanation }}</p></div>
              </section>
            }

            @if (d.ticket.triageType === 'Bug' || d.ticket.capturedCurl) {
              <section class="card">
                <div class="card-header">
                  <div><div class="card-title">Captured API call</div>
                    <div class="card-subtitle">{{ d.ticket.actionType === 'WriteDestructive' ? 'From the HRMS session — never replayed on the live app' : 'Captured by Playwright during reproduction' }}</div></div>
                </div>
                <div class="card-body">
                  <app-curl-viewer [curl]="d.ticket.capturedCurl" [status]="d.capturedHttpStatus" [preview]="d.ticket.responsePreview"
                                   [emptyText]="inFlight() ? 'Waiting for the agent to capture a request…' : 'No API call was captured for this ticket.'" />
                </div>
              </section>
            }

            @if (d.userScreenshotUrl || latestShot()) {
              <section class="card">
                <div class="card-header"><div class="card-title">Screenshots</div></div>
                <div class="card-body grid-2">
                  @if (d.userScreenshotUrl) {
                    <figure><img class="thumb" [src]="d.userScreenshotUrl" alt="Reporter screenshot" (click)="zoom(d.userScreenshotUrl, 'Reporter snapshot')" />
                      <figcaption class="xs muted">Reporter snapshot</figcaption></figure>
                  }
                  @if (latestShot(); as shot) {
                    <figure><img class="thumb" [src]="shot.url" alt="Playwright proof" (click)="zoom(shot.url, shot.caption)" />
                      <figcaption class="xs muted">{{ shot.caption }}</figcaption></figure>
                  }
                </div>
              </section>
            }

            <section class="card">
              <div class="card-header"><div><div class="card-title">Verification runs</div><div class="card-subtitle tnum">{{ d.runs.length }} run(s)</div></div></div>
              <div class="card-body">
                @if (d.runs.length === 0) {
                  <p class="small muted">{{ d.ticket.triageType === 'Bug' ? (inFlight() ? 'Reproduction in progress…' : 'No automated runs yet.') : 'Not applicable — this ticket was resolved by BRD triage.' }}</p>
                } @else {
                  <ol class="timeline">
                    @for (r of d.runs; track r.runId) {
                      <li [class.pass]="r.passed" [class.run-skip]="r.runType === 'SupportCheck'">
                        <span class="tl-dot"><app-icon [name]="r.passed ? 'check' : r.runType === 'SupportCheck' ? 'minus' : 'x'" [size]="11" [stroke]="3" /></span>
                        <div class="tl-body">
                          <div class="row between wrap">
                            <div class="row" style="gap:8px"><span class="strong small">{{ runLabel(r.runType) }}</span>
                              @if (r.runType === 'SupportCheck') { <span class="pill"><span class="dot"></span>Not replayed</span> }
                              @else { <span [class]="'pill ' + (r.passed ? 'success' : r.summary?.startsWith('INCONCLUSIVE') ? 'warning' : 'danger')"><span class="dot"></span>{{ runPill(r) }}</span> }
                              <app-http-badge [status]="r.httpStatus" /></div>
                            <span class="xs muted tnum" [title]="r.executedAt | fullDate">{{ r.executedAt | timeAgo }}</span>
                          </div>
                          @if (r.steps?.length) {
                            <ol class="run-steps" [attr.aria-label]="'Steps of ' + runLabel(r.runType)">
                              @for (st of r.steps; track st.index) {
                                <li class="run-step" [attr.data-outcome]="st.outcome">
                                  <span class="code-chip tnum">{{ st.index }}</span>
                                  <div class="run-step-body">
                                    <div class="row wrap" style="gap:6px">
                                      <span class="strong xs mono">{{ st.action }}</span>
                                      <span [class]="'pill ' + stepPill(st.outcome)"><span class="dot"></span>{{ stepLabel(st.outcome) }}</span>
                                      <span class="xs muted tnum">{{ st.durationMs }} ms</span>
                                    </div>
                                    @if (st.target) { <div class="xs mono muted truncate" [title]="st.target">{{ st.target }}</div> }
                                    @if (st.note) { <div class="xs secondary run-step-note">{{ st.note }}</div> }
                                  </div>
                                  @if (st.screenshotUrl) {
                                    <img class="run-step-shot" [src]="st.screenshotUrl" [alt]="'Screenshot after step ' + st.index" loading="lazy"
                                         (click)="zoom(st.screenshotUrl, runLabel(r.runType) + ' · step ' + st.index + ' · ' + st.action)" />
                                  }
                                </li>
                              }
                            </ol>
                          }
                          @if (r.summary) { <pre class="code-block" style="margin-top:8px">{{ r.summary }}</pre> }
                          <div class="row wrap" style="margin-top:8px;gap:8px">
                            @if (r.screenshotUrl) { <img class="mini" [src]="r.screenshotUrl" alt="Run screenshot" (click)="zoom(r.screenshotUrl, runLabel(r.runType) + ' · screenshot')" /> }
                            @if (r.apiCurl && r.apiCurl !== d.ticket.capturedCurl) {
                              <button class="link-btn xs" (click)="toggleRun(r.runId)">{{ openRuns()[r.runId] ? 'Hide' : 'Show' }} run cURL</button>
                            }
                          </div>
                          @if (openRuns()[r.runId]) { <div style="margin-top:8px"><app-curl-viewer [curl]="r.apiCurl" [status]="r.httpStatus" [preview]="r.responsePreview" /></div> }
                          @if (r.consoleErrors) { <details class="xs" style="margin-top:6px"><summary class="muted">Console errors</summary><pre class="code-block">{{ r.consoleErrors }}</pre></details> }
                        </div>
                      </li>
                    }
                  </ol>
                }
              </div>
            </section>

            @if (d.userJourney?.length) {
              <section class="card">
                <div class="card-header">
                  <div><div class="card-title">User journey</div>
                    <div class="card-subtitle tnum">{{ d.userJourney?.length }} step(s) the reporter took before reporting · oldest first</div></div>
                </div>
                <div class="card-body">
                  <ol class="journey">
                    @for (e of d.userJourney ?? []; track $index) {
                      <li [class.jr-write]="isWriteStep(e)" [class.jr-fail]="isFailedStep(e)">
                        <span class="jr-time mono xs muted tnum" [title]="e.at ?? ''">{{ clock(e.at) }}</span>
                        <span class="code-chip jr-type">{{ e.type }}</span>
                        <div class="jr-body">
                          <div class="small jr-main">
                            @switch (e.type) {
                              @case ('navigate') { <span class="mono xs">{{ e.route }}</span> }
                              @case ('api') { <span class="code-chip">{{ e.method }}</span><span class="mono xs truncate" [title]="e.url ?? ''">{{ endpoint(e.url) }}</span><app-http-badge [status]="e.status ?? null" /> }
                              @default {
                                <span class="truncate" [title]="e.label ?? ''">{{ e.label || e.tag || '—' }}</span>
                                @if (e.value) { <span class="mono xs secondary truncate" [title]="e.value">= {{ e.value }}</span> }
                                @if (isWriteStep(e)) { <span class="pill warning"><span class="dot"></span>Write</span> }
                              }
                            }
                          </div>
                          @if (e.selector || e.dialog || (e.type !== 'navigate' && e.type !== 'api' && e.route)) {
                            <div class="xs muted jr-sub">
                              @if (e.selector) { <span class="mono truncate" [title]="e.selector">{{ e.selector }}</span> }
                              @if (e.dialog) { <span class="truncate">in “{{ e.dialog }}”</span> }
                              @else if (e.type !== 'navigate' && e.type !== 'api' && e.route) { <span class="mono truncate" [title]="e.route">{{ e.route }}</span> }
                            </div>
                          }
                        </div>
                      </li>
                    }
                  </ol>
                </div>
              </section>
            }

            @if (d.reproSteps.length || d.consoleErrors.length || d.recentApiCalls.length) {
              <section class="card">
                <div class="card-header"><div class="card-title">Diagnostics</div></div>
                <div class="card-body stack lg">
                  @if (d.reproSteps.length) {
                    <div><div class="section-label" style="margin-bottom:8px">Repro plan</div>
                      <ol class="steps">@for (s of d.reproSteps; track $index) { <li><span class="code-chip">{{ s.action }}</span><span class="mono xs secondary" style="margin-left:8px">{{ s.url || s.selector }}{{ s.value ? ' = ' + s.value : '' }}</span></li> }</ol></div>
                  }
                  @if (d.recentApiCalls.length) {
                    <div><div class="section-label" style="margin-bottom:8px">Recent HRMS API calls</div>
                      <div class="table-wrap" style="border:1px solid var(--border);border-radius:var(--r-sm)"><table class="table">
                        <tbody>@for (c of d.recentApiCalls; track $index) {
                          <tr><td style="width:70px"><span class="code-chip">{{ c.method }}</span></td><td class="mono xs truncate" style="max-width:380px">{{ c.url }}</td>
                            <td style="width:110px"><app-http-badge [status]="c.status" /></td></tr>
                        }</tbody></table></div></div>
                  }
                  @if (d.consoleErrors.length) {
                    <div><div class="section-label" style="margin-bottom:8px">Browser console (reporter)</div><pre class="code-block">{{ d.consoleErrors.join('\\n') }}</pre></div>
                  }
                </div>
              </section>
            }
          </div>

          <aside class="stack lg rail">
            <section class="card">
              <div class="card-header"><div class="card-title">Details</div></div>
              <div class="card-body">
                <dl class="kv">
                  <dt>Project</dt><dd><span class="code-chip">{{ d.projectCode }}</span> {{ d.projectName }}</dd>
                  <dt>Module</dt><dd>{{ d.ticket.moduleName || '—' }}</dd>
                  <dt>Route</dt><dd class="mono xs">{{ d.ticket.routePath || '—' }}@if (d.moduleRoutePattern) { <div class="muted">matched {{ d.moduleRoutePattern }}</div> }</dd>
                  @if (reportedInside(); as inside) {
                    <dt>Reported inside</dt>
                    <dd class="small">{{ inside.title }}@if (inside.screen) { <div class="xs muted">on {{ inside.screen }}</div> }</dd>
                  }
                  <dt>Triage</dt><dd><app-status-badge kind="triage" [value]="d.ticket.triageType" /></dd>
                  <dt>Action</dt><dd>@if (d.ticket.actionType) { <app-status-badge kind="triage" [value]="d.ticket.actionType" /> } @else { — }</dd>
                  <dt>Reporter session</dt>
                  <dd>
                    @if (d.hasReporterToken && d.reporterTokenUsable) {
                      <span class="pill success" [title]="'Encrypted · ' + (d.ticket.reporterAuthTokenStorage ?? '')"><span class="dot"></span>Available</span>
                      @if (d.ticket.reporterAuthTokenExpiresAt) { <div class="xs muted tnum">until {{ d.ticket.reporterAuthTokenExpiresAt | fullDate }}</div> }
                    } @else if (d.hasReporterToken) {
                      <span class="pill warning"><span class="dot"></span>Expired</span>
                    } @else {
                      <span class="pill"><span class="dot"></span>{{ d.ticket.triageType ? 'Not stored' : 'Not provided' }}</span>
                      <div class="xs muted">Uses the project test login</div>
                    }
                  </dd>
                  <dt>Created</dt><dd class="tnum small">{{ d.ticket.createdAt | fullDate }}</dd>
                  <dt>Updated</dt><dd class="tnum small">{{ d.ticket.updatedAt | fullDate }}</dd>
                  @if (d.ticket.devFixNote) { <dt>Dev note</dt><dd class="small">{{ d.ticket.devFixNote }}</dd> }
                </dl>
              </div>
            </section>

            <section class="card">
              <div class="card-header"><div class="card-title">Assigned team</div></div>
              <div class="card-body">
                @if (d.team; as team) {
                  <div class="row" style="gap:10px;margin-bottom:12px">
                    <div class="avatar lead">{{ initials(team.leadName) }}</div>
                    <div style="min-width:0"><div class="small strong">{{ team.teamName }}</div><div class="xs muted mono truncate">Lead · {{ team.leadEmail }}</div></div>
                  </div>
                  @for (m of team.members; track m.memberId) {
                    <div class="row small" style="padding:4px 0"><div class="avatar" style="width:22px;height:22px;font-size:10px">{{ initials(m.memberName) }}</div>
                      <span class="grow truncate">{{ m.memberName }}</span><span class="xs muted">{{ m.role }}</span></div>
                  } @empty { <p class="xs muted">No members — bug emails have no recipients.</p> }
                } @else {
                  <p class="small muted">No team is assigned to {{ d.projectCode }}. <a routerLink="/projects">Assign one</a> so emails are delivered.</p>
                }
              </div>
            </section>

            <section class="card action-panel">
              <div class="card-header"><div class="card-title">Actions</div></div>
              <div class="card-body stack">
                @if (d.ticket.status === 'NoIssueFound') {
                  <p class="small muted">The agent opened the page and everything worked, so the reporter was told no issue was found and the ticket was closed.</p>
                } @else if (d.ticket.triageType === 'SupportTool') {
                  @switch (pageCheck()) {
                    @case ('passed') { <p class="small muted">This report is about the support window itself. The agent also checked the HRMS page read-only and it works, so no HRMS developer was notified. The reporter was asked to try again.</p> }
                    @case ('inconclusive') { <p class="small muted">This report is about the support window itself. The HRMS page could not be checked (see Verification runs), so no developer was notified yet. Re-run verification once the HRMS is reachable.</p> }
                    @default { <p class="small muted">This report is about the support window itself. The HRMS page was not checked (older ticket), so no HRMS developer was notified. Re-run verification to check the page now.</p> }
                  }
                } @else if (d.ticket.triageType !== 'Bug') {
                  <p class="small muted">{{ d.ticket.triageType ? 'No developer action is required — this ticket was resolved by BRD triage.' : 'The agent is still analyzing this ticket.' }}</p>
                } @else if (d.ticket.actionType === 'WriteDestructive') {
                  @switch (d.ticket.status) {
                    @case ('PendingUserConfirm') {
                      <p class="small secondary">Developer confirmed a fix. Waiting for the reporter to confirm: “Yes, it works” closes the ticket, “Still broken” escalates it to the Team Lead.</p>
                      @if (!hasReporterEmail()) {
                        <div class="callout warning">
                          <app-icon name="alert" class="callout-icon" />
                          <div><h4>No reporter email</h4><p>The confirmation request could not be sent. Ask the reporter and record their answer below.</p></div>
                        </div>
                      } @else {
                        <p class="small muted">The reporter got a 2-click email. If they answered another way (phone, chat), record it here.</p>
                      }
                      <div class="field">
                        <label class="label" for="rc-by">Recorded by</label>
                        <input id="rc-by" class="input" maxlength="200" [value]="rcBy()" (input)="rcBy.set($any($event.target).value)" placeholder="Your name or email" />
                      </div>
                      <div class="field">
                        <label class="label" for="rc-note">How did the reporter answer?</label>
                        <textarea id="rc-note" class="textarea" maxlength="300" [value]="rcNote()" (input)="rcNote.set($any($event.target).value)" placeholder="e.g. Called the reporter; saving a cluster works now"></textarea>
                      </div>
                      <button class="btn btn-primary btn-block" [disabled]="recording() || !rcValid()" (click)="recordAnswer('fixed')">
                        @if (recording() === 'fixed') { <span class="spinner"></span> } @else { <app-icon name="checkCircle" /> } Reporter says it works
                      </button>
                      <button class="btn btn-secondary btn-block" [disabled]="recording() || !rcValid()" (click)="recordAnswer('broken')">
                        @if (recording() === 'broken') { <span class="spinner"></span> } @else { <app-icon name="xCircle" /> } Still broken
                      </button>
                      @if (!rcValid()) { <span class="hint">Fill in who is recording and a short note (5+ characters).</span> }
                    }
                    @case ('Closed') { <p class="small muted">The developer confirmed a fix and the reporter confirmed it works, so the ticket is closed.</p> }
                    @case ('WontFix') { <p class="small muted">The development team marked this as won't fix.</p> }
                    @default {
                      <p class="small secondary">Write/destructive bugs go in order: the developer confirms the fix on the verification page, then the reporter confirms it works.</p>
                      @if (d.ticket.status === 'Escalated') { <p class="small muted">The reporter said it is still broken. The developer confirms the new fix on the same page.</p> }
                      @if (canReply()) {
                        <a class="btn btn-primary btn-block" [routerLink]="['/dev-verify', d.ticket.ticketCode]"><app-icon name="shield" /> Open Dev Verification Page</a>
                        <button class="btn btn-secondary btn-block" (click)="copy(d.devVerifyUrl)"><app-icon name="link" /> Copy link for developer</button>
                      } @else {
                        <span class="hint">The developer step opens once the ticket is awaiting a fix.</span>
                      }
                    }
                  }
                } @else {
                  <p class="small secondary">Simulates a developer's email reply. It is classified exactly like a real IMAP reply; “Fixed” triggers an automatic Playwright retest.</p>
                  <div class="field">
                    <label class="label" for="sim-from">Developer</label>
                    <select id="sim-from" class="select" (change)="simSender.set($any($event.target).value)">
                      @for (m of d.team?.members ?? []; track m.memberId) { <option [value]="m.email" [selected]="m.email === simSender()">{{ m.memberName }} · {{ m.email }}</option> }
                      @if (!d.team?.members?.length) { <option value="">developer (no team members)</option> }
                    </select>
                  </div>
                  <div class="field">
                    <label class="label" for="sim-text">Reply text</label>
                    <textarea id="sim-text" class="textarea" [value]="simText()" (input)="simText.set($any($event.target).value)" placeholder="Write the developer's reply…"></textarea>
                  </div>
                  <button class="btn btn-primary btn-block" [disabled]="simulating() || simText().trim().length < 2 || !canReply()" (click)="simulate()">
                    @if (simulating()) { <span class="spinner"></span> } @else { <app-icon name="mail" /> } Simulate developer reply
                  </button>
                  @if (!canReply()) { <span class="hint">Replies apply while the ticket awaits a fix or more info.</span> }
                }
                @if (canRerun()) {
                  <div class="divider" style="margin:4px 0"></div>
                  <button class="btn btn-secondary btn-block" [disabled]="rerunning()" (click)="rerun()">
                    @if (rerunning()) { <span class="spinner"></span> } @else { <app-icon name="refresh" /> } Re-run verification
                  </button>
                  <span class="hint">Runs triage and the Playwright check again with the latest logic{{ d.reporterTokenUsable ? ', as the reporter' : '' }}. Emails go out only if the outcome changes.</span>
                }
              </div>
            </section>
          </aside>
        </div>
      }
    </div>
    <app-lightbox [src]="zoomSrc()" [caption]="zoomCaption()" (closed)="zoomSrc.set(null)" />
  `,
  styles: [`
    .back { color: var(--ink-2); width: fit-content; }
    .head { margin: 14px 0 18px; }
    .head h1 { font-size: 20px; font-weight: 600; margin: 10px 0 4px; line-height: 1.35; }
    .code-chip.lg { height: 26px; font-size: 13px; padding: 0 9px; }
    .desc { white-space: pre-wrap; font-size: 14px; line-height: 1.65; }
    .rule { color: var(--ink) !important; font-size: 13.5px !important; line-height: 1.6; }
    figure { margin: 0; display: flex; flex-direction: column; gap: 6px; }
    .timeline { list-style: none; margin: 0; padding: 0; }
    .timeline li { position: relative; padding: 0 0 18px 30px; }
    .timeline li:last-child { padding-bottom: 0; }
    .timeline li::before { content: ''; position: absolute; left: 9px; top: 22px; bottom: 0; width: 2px; background: var(--border); }
    .timeline li:last-child::before { display: none; }
    .tl-dot { position: absolute; left: 0; top: 1px; width: 20px; height: 20px; border-radius: 50%; display: grid; place-items: center; background: var(--danger); color: var(--on-accent); }
    .pass .tl-dot { background: var(--success); }
    .run-skip .tl-dot { background: var(--ink-3); }
    .run-steps { list-style: none; margin: 10px 0 0; padding: 0; display: flex; flex-direction: column; gap: 6px; }
    .run-step { display: flex; align-items: flex-start; gap: 10px; padding: 8px 10px; border: 1px solid var(--border); border-radius: var(--r-md); background: var(--surface-hover); min-width: 0; }
    .run-step[data-outcome='failed'] { border-color: var(--danger-border); background: var(--danger-bg); }
    .run-step[data-outcome='blocked'] { border-color: var(--warning-border); background: var(--warning-bg); }
    .run-step-body { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
    .run-step-note { overflow-wrap: anywhere; }
    .run-step-shot { flex: none; width: 120px; height: 72px; object-fit: cover; object-position: top; border-radius: 6px; border: 1px solid var(--border); cursor: zoom-in; }
    @media (max-width: 560px) { .run-step { flex-wrap: wrap; } .run-step-shot { width: 100%; height: 140px; } }
    .mini { width: 132px; height: 80px; object-fit: cover; object-position: top; border-radius: 6px; border: 1px solid var(--border); cursor: zoom-in; }
    .steps { margin: 0; padding-left: 18px; display: flex; flex-direction: column; gap: 6px; }
    .avatar.lead { background: var(--accent-gradient); color: var(--on-accent); border: 0; }
    .journey { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; }
    .journey li { display: grid; grid-template-columns: 62px 74px minmax(0, 1fr); gap: 10px; align-items: start; padding: 7px 8px; border-left: 2px solid var(--border); }
    .journey li.jr-write { border-left-color: var(--warning); }
    .journey li.jr-fail { border-left-color: var(--danger); background: var(--danger-bg); border-radius: 0 var(--r-xs) var(--r-xs) 0; }
    .jr-time { padding-top: 3px; }
    .jr-type { justify-self: start; }
    .jr-body { min-width: 0; display: flex; flex-direction: column; gap: 2px; }
    .jr-main, .jr-sub { display: flex; align-items: center; gap: 8px; min-width: 0; }
    .jr-sub { gap: 10px; }
    @media (max-width: 560px) {
      .journey li { grid-template-columns: 54px minmax(0, 1fr); }
      .jr-type { grid-column: 2; grid-row: 1; }
      .jr-body { grid-column: 1 / -1; }
    }
  `]
})
export class TicketDetailComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly page = inject(PageService);
  private readonly confirm = inject(ConfirmService);
  protected readonly rerunning = signal(false);
  /** Keeps polling briefly after a re-run is queued, until the worker picks it up. */
  private watchUntil = 0;
  protected readonly canRerun = computed(() => {
    const s = this.detail()?.ticket.status ?? '';
    return !!s && !IN_FLIGHT_STATUSES.includes(s) && s !== 'RetestQueued' && s !== 'PendingUserConfirm';
  });

  /** Bound from the :ticketCode route parameter. */
  readonly ticketCode = input.required<string>();
  protected readonly initials = initials;
  protected readonly detail = signal<TicketDetail | null>(null);
  protected readonly loading = signal(true);
  protected readonly notFound = signal(false);
  protected readonly zoomSrc = signal<string | null>(null);
  protected readonly zoomCaption = signal('');
  protected readonly openRuns = signal<Record<number, boolean>>({});
  protected readonly simSender = signal('');
  protected readonly simText = signal('');
  protected readonly simulating = signal(false);

  protected readonly inFlight = computed(() => IN_FLIGHT_STATUSES.includes(this.detail()?.ticket.status ?? ''));
  /** Top-most dialog open when the report was made (from the HRMS widget's pageContext), if any. */
  protected readonly reportedInside = computed(() => {
    const json = this.detail()?.ticket.pageContextJson;
    if (!json) return null;
    try {
      const ctx = JSON.parse(json) as { screenTitle?: string; dialogs?: { title?: string }[] };
      const top = ctx.dialogs?.[ctx.dialogs.length - 1]?.title;
      return top ? { title: top, screen: ctx.screenTitle ?? null } : null;
    } catch { return null; }
  });
  protected readonly canReply = computed(() => ['AwaitingFix', 'NeedsMoreInfo', 'Escalated'].includes(this.detail()?.ticket.status ?? ''));
  /** Record the reporter's answer (write track, PendingUserConfirm). */
  protected readonly rcBy = signal('');
  protected readonly rcNote = signal('');
  protected readonly recording = signal<'fixed' | 'broken' | null>(null);
  protected readonly rcValid = computed(() => this.rcBy().trim().length >= 3 && this.rcNote().trim().length >= 5);
  protected readonly hasReporterEmail = computed(() => (this.detail()?.ticket.reporterEmail ?? '').includes('@'));
  protected readonly headline = computed(() => {
    const text = this.detail()?.ticket.description ?? '';
    const first = text.split(/\r?\n/)[0] ?? '';
    return first.length > 140 ? first.slice(0, 140) + '…' : first;
  });
  /** Support-window tickets: result of the read-only page check (newest Initial/Rerun run). 'none' on tickets from before the check existed. */
  protected readonly pageCheck = computed<'passed' | 'inconclusive' | 'none'>(() => {
    const run = this.detail()?.runs.find(r => r.runType === 'Initial' || r.runType === 'Rerun');
    if (!run) return 'none';
    return run.passed ? 'passed' : (run.summary ?? '').startsWith('INCONCLUSIVE') ? 'inconclusive' : 'none';
  });
  protected readonly latestShot = computed(() => {
    const run = this.detail()?.runs.find(r => r.screenshotUrl && r.runType !== 'HrmsCapture');
    return run?.screenshotUrl ? { url: run.screenshotUrl, caption: `Playwright proof · ${this.runLabel(run.runType)}` } : null;
  });

  constructor() {
    this.page.set({ section: 'Support Tickets', title: 'Ticket' }, inject(DestroyRef));
    effect(() => {
      const code = this.ticketCode();
      this.page.set({ section: 'Support Tickets', title: code.toUpperCase() });
      this.detail.set(null);
      this.loading.set(true);
      void this.load();
    });
    const timer = setInterval(() => {
      if (this.inFlight() || this.detail()?.ticket.status === 'RetestQueued' || Date.now() < this.watchUntil) void this.load();
    }, 4000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  private async load(): Promise<void> {
    try {
      const d = await this.api.ticket(this.ticketCode());
      this.detail.set(d);
      this.notFound.set(false);
      if (!this.simSender() && d.team?.members.length) this.simSender.set(d.team.members[0]!.email);
    } catch (e) {
      if ((e as { status?: number }).status === 404) this.notFound.set(true);
      else this.toast.error('Could not load ticket', e);
    } finally {
      this.loading.set(false);
    }
  }

  /** Same write-control words the agent uses (JourneyAnalyzer.WriteControlRx). */
  private static readonly writeRx = /\b(save|submit|delete|remove|approve|approved|reject|rejected|confirm|update|apply|send|upload|post|publish|cancel request|withdraw|sign)\b/i;
  protected isWriteStep(e: JourneyEvent): boolean { return e.type === 'click' && TicketDetailComponent.writeRx.test(`${e.label ?? ''} ${e.selector ?? ''}`); }
  protected isFailedStep(e: JourneyEvent): boolean { return e.type === 'error' || e.type === 'toast' || (e.type === 'api' && (e.status === 0 || (e.status ?? 0) >= 400)); }
  protected clock(at: string | null): string {
    const d = at ? new Date(at) : null;
    return d && !isNaN(d.getTime()) ? d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false }) : '—';
  }
  protected endpoint(url: string | null | undefined): string {
    if (!url) return '—';
    try { return new URL(url).pathname; } catch { return url.split('?')[0] ?? url; }
  }

  protected runLabel(type: string): string {
    return type === 'Initial' || type === 'InitialRepro' ? 'Initial reproduction' : type === 'Retest' ? 'Retest after fix'
      : type === 'Rerun' ? 'Re-verification' : type === 'HrmsCapture' ? 'HRMS capture' : type === 'SupportCheck' ? 'Support window check'
      : type === 'DevNotBug' ? 'Developer: not a code bug' : type === 'DevConfirm' ? 'Developer confirmed' : type === 'ReporterConfirm' ? 'Reporter confirmed' : type;
  }

  /** Pill text of a run in the timeline. */
  /** Per-step outcome → pill tone / text (spec targeted-reproduction.md AC-5). */
  protected stepPill(o: string): string { return o === 'passed' ? 'success' : o === 'failed' ? 'danger' : o === 'blocked' ? 'warning' : ''; }
  protected stepLabel(o: string): string { return o === 'blocked' ? 'Write not replayed' : o === 'skipped' ? 'Not run' : o === 'failed' ? 'Failed' : 'Passed'; }

  protected runPill(r: { runType: string; passed: boolean; summary?: string | null }): string {
    if (r.runType === 'DevConfirm') return 'Confirmed';
    if (r.runType === 'DevNotBug') return 'Closed';
    if (r.runType === 'ReporterConfirm') return r.passed ? 'Works' : 'Still broken';
    if (r.passed) return 'Passed';
    if (r.summary?.startsWith('INCONCLUSIVE')) return 'Inconclusive';
    return r.runType === 'HrmsCapture' ? 'Captured' : 'Failed';
  }

  protected async recordAnswer(outcome: 'fixed' | 'broken'): Promise<void> {
    const d = this.detail();
    if (!d || !this.rcValid()) return;
    const ok = await this.confirm.ask(outcome === 'fixed'
      ? { title: `Close ${d.ticket.ticketCode}?`, message: 'Record that the reporter confirmed the fix works. The ticket is closed.', confirmLabel: 'Reporter says it works' }
      : { title: `Escalate ${d.ticket.ticketCode}?`, message: 'Record that the reporter says it is still broken. The ticket is escalated and the Team Lead is emailed with the evidence.', confirmLabel: 'Still broken', danger: true });
    if (!ok) return;
    this.recording.set(outcome);
    try {
      const r = await this.api.reporterConfirm(d.ticket.ticketCode, { outcome, recordedBy: this.rcBy().trim(), note: this.rcNote().trim() });
      this.toast.success(r.status === 'Closed' ? 'Ticket closed' : 'Ticket escalated', r.status === 'Closed' ? 'The reporter confirmed the fix works.' : 'The Team Lead was emailed.');
      this.rcNote.set('');
      await this.load();
    } catch (e) {
      this.toast.error('Could not record the answer', e);
      await this.load();
    } finally {
      this.recording.set(null);
    }
  }

  protected async rerun(): Promise<void> {
    const d = this.detail();
    if (!d) return;
    const ok = await this.confirm.ask({
      title: `Re-run ${d.ticket.ticketCode}?`,
      message: 'The agent will triage this ticket again and repeat the Playwright check. If the outcome changes (for example the bug no longer reproduces), the reporter and team are emailed.',
      confirmLabel: 'Re-run verification'
    });
    if (!ok) return;
    this.rerunning.set(true);
    try {
      await this.api.rerun(d.ticket.ticketCode);
      this.watchUntil = Date.now() + 120_000;
      this.toast.success('Re-verification queued', 'The ticket updates live as the agent works.');
      await this.load();
    } catch (e) {
      this.toast.error('Could not re-run verification', e);
    } finally {
      this.rerunning.set(false);
    }
  }

  protected zoom(src: string, caption: string): void { this.zoomCaption.set(caption); this.zoomSrc.set(src); }
  protected toggleRun(id: number): void { this.openRuns.update(x => ({ ...x, [id]: !x[id] })); }

  protected async copy(text: string): Promise<void> {
    try { await navigator.clipboard.writeText(text); this.toast.success('Link copied'); }
    catch { this.toast.error('Could not access the clipboard'); }
  }

  protected async simulate(): Promise<void> {
    const d = this.detail();
    if (!d) return;
    this.simulating.set(true);
    try {
      const r = await this.api.simulateReply(d.ticket.ticketCode, this.simSender() || null, this.simText().trim());
      const next = r.classification === 'Fixed' ? 'A Playwright retest has been queued.' : r.classification === 'WontFix' ? 'Reporter and lead were notified.' : 'The reporter was asked for more details.';
      this.toast.success(`Classified as ${r.classification}`, next);
      this.simText.set('');
      await this.load();
    } catch (e) {
      this.toast.error('Could not simulate reply', e);
    } finally {
      this.simulating.set(false);
    }
  }
}
