import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { HrmsIssueAccepted, Project } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { IconComponent } from '../../shared/icon.component';
import { ModalComponent } from '../../shared/modal.component';

type SnippetTab = 'curl' | 'angular' | 'fetch';

interface FieldDoc { name: string; type: string; required: boolean; description: string; }

@Component({
  selector: 'app-integration-page',
  imports: [ReactiveFormsModule, RouterLink, IconComponent, ModalComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>HRMS API & Kit</h1>
        <p>Your HRMS talks to two endpoints. The drop-in Angular kit adds a <strong>Help</strong> button: its window opens on an assistant that guides users through processes from your BRDs, SOPs and PRDs, and a <strong>Report a bug</strong> button captures the page, recent API calls (as cURL) and an optional screenshot.</p>
      </div>

      @if (projects().length === 0 && !loading()) {
        <div class="callout warning" style="margin-bottom:16px">
          <app-icon name="alert" class="callout-icon" />
          <div class="grow"><h4>No project registered</h4><p>The endpoint rejects issues whose <span class="mono">projectCode</span> is not in Project Master (HTTP 404). Register your HRMS first.</p></div>
          <a class="btn btn-secondary btn-sm" routerLink="/projects" [queryParams]="{ new: 1 }">Go to Project Master</a>
        </div>
      }

      <section class="card endpoint">
        <div class="card-body">
          <div class="row wrap" style="gap:12px">
            <span class="method">POST</span>
            <code class="url grow truncate">{{ api.issuesEndpoint }}</code>
            <button class="btn btn-secondary btn-sm" (click)="copy(api.issuesEndpoint, 'Endpoint URL')"><app-icon name="copy" [size]="14" /> Copy</button>
            <a class="btn btn-ghost btn-sm" [href]="api.base + '/swagger'" target="_blank" rel="noopener"><app-icon name="external" [size]="14" /> Swagger</a>
            <button class="btn btn-primary btn-sm" (click)="openTest()" [disabled]="projects().length === 0"><app-icon name="send" [size]="14" /> Send test issue</button>
          </div>
          <div class="row wrap small muted" style="margin-top:12px;gap:16px">
            <span class="row" style="gap:6px"><span class="pill success"><span class="dot"></span>202</span> Accepted — triage queued</span>
            <span class="row" style="gap:6px"><span class="pill warning"><span class="dot"></span>400</span> Validation error</span>
            <span class="row" style="gap:6px"><span class="pill warning"><span class="dot"></span>404</span> Unknown projectCode</span>
            <span class="row" style="gap:6px"><span class="pill"><span class="dot"></span>409</span> Project inactive</span>
          </div>
          <div class="row wrap" style="gap:12px;margin-top:14px;padding-top:14px;border-top:1px solid var(--border)">
            <span class="method">POST</span>
            <code class="url grow truncate" [title]="api.knowledgeStreamEndpoint">{{ api.knowledgeStreamEndpoint }}</code>
            <button class="btn btn-secondary btn-sm" (click)="copy(api.knowledgeStreamEndpoint, 'Help assistant stream endpoint')"><app-icon name="copy" [size]="14" /> Copy</button>
          </div>
          <div class="row wrap" style="gap:12px;margin-top:8px">
            <span class="method">POST</span>
            <code class="url grow truncate" [title]="api.knowledgeEndpoint">{{ api.knowledgeEndpoint }}</code>
            <button class="btn btn-secondary btn-sm" (click)="copy(api.knowledgeEndpoint, 'Help assistant endpoint')"><app-icon name="copy" [size]="14" /> Copy</button>
          </div>
          <p class="small muted" style="margin-top:8px">Help assistant, called by the kit's support window: answers only from the project's documents (every module's BRDs, SOPs and PRDs) and names the source document, otherwise replies that the question is outside its knowledge. The kit uses <code>/ask/stream</code> (server-sent events: the answer appears while it is written); <code>/ask</code> returns the same answer in one response for older copies of the kit. 200 · 404 · 409 · 429 (20 questions/min per user IP, shared).</p>
        </div>
      </section>

      <div class="grid-2" style="margin-top:16px;align-items:start">
        <section class="card">
          <div class="card-header"><div class="card-title">Request body</div><span class="xs muted">application/json</span></div>
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Field</th><th>Type</th><th>Description</th></tr></thead>
              <tbody>
                @for (f of fields; track f.name) {
                  <tr><td><span class="mono small strong">{{ f.name }}</span>@if (f.required) { <span class="req">required</span> }</td>
                    <td class="mono xs muted">{{ f.type }}</td><td class="small secondary">{{ f.description }}</td></tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        <div class="stack lg">
          <section class="card">
            <div class="card-header">
              <div class="tabs">
                @for (t of tabs; track t.key) { <button class="tab" [class.active]="tab() === t.key" (click)="tab.set(t.key)">{{ t.label }}</button> }
              </div>
              @if (projects().length > 1) {
                <select class="select" style="width:150px" (change)="snippetCode.set($any($event.target).value)" aria-label="Project for snippets">
                  @for (p of projects(); track p.projectId) { <option [value]="p.projectCode">{{ p.projectCode }}</option> }
                </select>
              }
            </div>
            <div class="card-body">
              <div class="terminal">
                <div class="terminal-bar"><span class="lights"><i></i><i></i><i></i></span><span class="grow">{{ tabLabel() }}</span>
                  <button class="btn-term" (click)="copy(snippet(), 'Snippet')"><app-icon name="copy" [size]="13" /> Copy</button></div>
                <pre>{{ snippet() }}</pre>
              </div>
            </div>
          </section>

          <section class="card">
            <div class="card-header"><div class="card-title">Response · 202 Accepted</div></div>
            <div class="card-body"><pre class="code-block">{{ acceptedDoc() }}</pre></div>
          </section>
        </div>
      </div>

      <section class="card" style="margin-top:16px">
        <div class="card-header"><div><div class="card-title">Drop-in kit for your Angular HRMS</div><div class="card-subtitle">Files in <span class="mono">hrms-integration-kit/</span> — full steps in INTEGRATION.md</div></div></div>
        <div class="card-body">
          <ol class="kit">
            @for (s of kitSteps; track $index; let i = $index) {
              <li><span class="num">{{ i + 1 }}</span><div><div class="small strong">{{ s.title }}</div><div class="small secondary">{{ s.body }}</div>@if (s.code) { <code class="xs">{{ s.code }}</code> }</div></li>
            }
          </ol>
        </div>
      </section>
    </div>

    <app-modal [open]="testOpen()" [width]="560" title="Send a test issue" subtitle="Submits to POST /api/hrms/issues exactly like the HRMS widget." (closed)="testOpen.set(false)">
      @if (result(); as r) {
        <div class="stack fade-in" style="align-items:center;text-align:center;padding:12px 0">
          <div class="ok"><app-icon name="check" [size]="20" [stroke]="2.5" /></div>
          <div class="small">Issue accepted — the agent is triaging it now.</div>
          <span class="code-chip" style="height:30px;font-size:15px;padding:0 12px">{{ r.ticketCode }}</span>
        </div>
      } @else {
        <form [formGroup]="form" (ngSubmit)="submitTest()" id="testForm" class="stack">
          <div class="grid-2">
            <div class="field"><label class="label" for="ti-project">Project</label>
              <select id="ti-project" class="select" formControlName="projectCode">@for (p of projects(); track p.projectId) { <option [value]="p.projectCode">{{ p.projectCode }} — {{ p.projectName }}</option> }</select></div>
            <div class="field"><label class="label" for="ti-module">Module name <span class="opt">(optional)</span></label><input id="ti-module" class="input" formControlName="moduleName" /></div>
          </div>
          <div class="grid-2">
            <div class="field"><label class="label" for="ti-route">Route path</label><input id="ti-route" class="input mono" formControlName="routePath" placeholder="/path/in/hrms" /></div>
            <div class="field"><label class="label" for="ti-url">Page URL <span class="opt">(optional)</span></label><input id="ti-url" class="input mono" formControlName="pageUrl" [placeholder]="selectedBase() + '/…'" /></div>
          </div>
          <div class="field"><label class="label" for="ti-desc">What went wrong?</label>
            <textarea id="ti-desc" class="textarea" formControlName="description" [class.invalid]="form.controls.description.touched && form.controls.description.invalid"></textarea>
            <span class="hint">Minimum 5 characters. The agent triages it against the matched module's BRD.</span></div>
          <div class="grid-2">
            <div class="field"><label class="label" for="ti-email">Reporter email</label><input id="ti-email" class="input" type="email" formControlName="reporterEmail" /></div>
            <div class="field"><label class="label" for="ti-role">Reporter role <span class="opt">(optional)</span></label><input id="ti-role" class="input" formControlName="reporterRole" /></div>
          </div>
        </form>
      }
      <ng-container modal-footer>
        @if (result(); as r) {
          <button class="btn btn-secondary" (click)="result.set(null)">Send another</button>
          <a class="btn btn-primary" [routerLink]="['/tickets', r.ticketCode]" (click)="testOpen.set(false)">Track ticket <app-icon name="arrowRight" [size]="14" /></a>
        } @else {
          <button class="btn btn-secondary" (click)="testOpen.set(false)">Cancel</button>
          <button class="btn btn-primary" type="submit" form="testForm" [disabled]="sending()">@if (sending()) { <span class="spinner"></span> } Submit issue</button>
        }
      </ng-container>
    </app-modal>
  `,
  styles: [`
    .method { height: 26px; padding: 0 9px; border-radius: 6px; background: var(--success-bg); color: var(--success); font: 600 12px/26px var(--mono); }
    .url { font: 500 13.5px var(--mono); color: var(--ink); background: var(--subtle); border: 1px solid var(--border); border-radius: 6px; padding: 5px 10px; min-width: 0; }
    .req { margin-left: 6px; font-size: 10.5px; color: var(--danger); font-weight: 500; }
    .kit { list-style: none; margin: 0; padding: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 16px; }
    .kit li { display: flex; gap: 12px; }
    .kit code { display: inline-block; margin-top: 6px; padding: 3px 7px; background: var(--subtle); border: 1px solid var(--border); border-radius: 5px; word-break: break-all; }
    .num { width: 22px; height: 22px; border-radius: 50%; background: var(--accent-gradient); color: var(--on-accent); display: grid; place-items: center; font: 600 11px var(--font); flex: none; }
    .ok { width: 44px; height: 44px; border-radius: 50%; display: grid; place-items: center; background: var(--success-bg); color: var(--success); border: 1px solid var(--success-border); }
  `]
})
export class IntegrationPageComponent {
  protected readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly status = inject(SetupStatusService);
  private readonly fb = inject(FormBuilder);

  protected readonly projects = signal<Project[]>([]);
  protected readonly loading = signal(true);
  protected readonly tab = signal<SnippetTab>('curl');
  protected readonly snippetCode = signal<string | null>(null);
  protected readonly testOpen = signal(false);
  protected readonly sending = signal(false);
  protected readonly result = signal<HrmsIssueAccepted | null>(null);
  private readonly formProject = signal('');

  protected readonly tabs: { key: SnippetTab; label: string }[] = [{ key: 'curl', label: 'cURL' }, { key: 'angular', label: 'Angular' }, { key: 'fetch', label: 'fetch' }];
  protected readonly fields: FieldDoc[] = [
    { name: 'projectCode', type: 'string', required: true, description: 'Code registered in Project Master.' },
    { name: 'description', type: 'string', required: true, description: 'What the user typed (min 5 chars).' },
    { name: 'moduleName', type: 'string', required: false, description: 'Fallback module match if no route pattern matches.' },
    { name: 'routePath', type: 'string', required: false, description: 'Angular route, e.g. router.url. Used for module matching.' },
    { name: 'pageUrl', type: 'string', required: false, description: 'Full browser URL. Playwright opens this page first.' },
    { name: 'reporterEmail', type: 'string', required: false, description: 'Receives explanations and 2-click confirmations.' },
    { name: 'reporterRole', type: 'string', required: false, description: 'Role of the logged-in user.' },
    { name: 'screenshotBase64', type: 'data URL', required: false, description: 'PNG/JPEG ≤ 10 MB; sent to triage as an image.' },
    { name: 'consoleErrors', type: 'string[]', required: false, description: 'Recent browser console errors.' },
    { name: 'recentApiCalls', type: 'object[]', required: false, description: 'Last ≤10 calls: url, method, status, curl, responsePreview, timestamp.' },
    { name: 'authToken', type: 'string', required: false, description: "Reporter's HRMS JWT. Encrypted at rest, used only for read-only reproduction, purged when the ticket closes or expires." },
    { name: 'authTokenStorageKey', type: 'string', required: false, description: 'Key the HRMS stores the token under (e.g. "token"); Playwright seeds it before the page loads.' },
    { name: 'authTokenStorage', type: 'string', required: false, description: 'localStorage | sessionStorage | header. The header name/format is learned from the captured calls (e.g. AuthToken).' },
    { name: 'authStorageSnapshot', type: 'object', required: false, description: '{ localStorage, sessionStorage } copy restored before the HRMS loads so it boots as the reporter. Encrypted with the token.' }
  ];
  protected readonly kitSteps = [
    { title: 'Copy the kit', body: 'Add the two .ts files to your HRMS (e.g. src/app/support/).', code: 'support-capture.interceptor.ts · support-header-widget.component.ts' },
    { title: 'Register the interceptor', body: 'Add it last so auth headers appear in captured cURLs.', code: 'withInterceptors([..., supportCaptureInterceptor])' },
    { title: 'Exclude the agent URL', body: 'Skip your JWT interceptor for requests to the TARS API.', code: "if (req.url.startsWith(SUPPORT_AGENT_API_URL)) return next(req);" },
    { title: 'Place the button', body: 'Drop the widget into your header; point it at your JWT so triage runs as the reporter.', code: '<app-support-header-widget variant="icon" projectCode="…" tokenStorageKey="token" />' },
    { title: 'Allow CORS', body: 'Add your HRMS origin to App:AllowedCorsOrigins in the API appsettings.json.', code: '"AllowedCorsOrigins": ["https://hrms…"]' }
  ];

  protected readonly form = this.fb.nonNullable.group({
    projectCode: ['', Validators.required],
    moduleName: [''],
    routePath: [''],
    pageUrl: [''],
    description: ['', [Validators.required, Validators.minLength(5)]],
    reporterEmail: ['', Validators.email],
    reporterRole: ['']
  });

  protected readonly code = computed(() => this.snippetCode() ?? this.projects()[0]?.projectCode ?? 'YOUR_PROJECT_CODE');
  protected readonly selectedBase = computed(() => this.projects().find(p => p.projectCode === this.formProject())?.baseUrl ?? 'https://hrms');
  protected readonly tabLabel = computed(() => ({ curl: 'bash', angular: 'typescript · Angular HttpClient', fetch: 'javascript · fetch' })[this.tab()]);

  protected readonly snippet = computed(() => {
    const url = this.api.issuesEndpoint;
    const body = `{
  "projectCode": "${this.code()}",
  "moduleName": "<module name>",
  "routePath": "<router.url>",
  "pageUrl": "<window.location.href>",
  "description": "<what the user typed>",
  "reporterEmail": "<user email>",
  "reporterRole": "<user role>",
  "consoleErrors": [],
  "recentApiCalls": [],
  "authToken": "<current HRMS JWT>",
  "authTokenStorageKey": "<localStorage key, e.g. token>",
  "authTokenStorage": "localStorage"
}`;
    switch (this.tab()) {
      case 'curl': return `curl -X POST '${url}' \\\n  -H 'Content-Type: application/json' \\\n  --data-raw '${body.replace(/\n\s*/g, ' ')}'`;
      case 'angular': return `import { HttpClient, HttpContext } from '@angular/common/http';
import { SKIP_SUPPORT_CAPTURE } from './support-capture.interceptor';

this.http.post<{ ticketCode: string; trackingUrl: string }>(
  '${url}',
  ${body.replace(/\n/g, '\n  ')},
  { context: new HttpContext().set(SKIP_SUPPORT_CAPTURE, true) }
).subscribe(res => console.log('Ticket', res.ticketCode));`;
      default: return `const res = await fetch('${url}', {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(${body.replace(/\n/g, '\n  ')})
});
const { ticketCode, trackingUrl } = await res.json(); // 202 Accepted`;
    }
  });

  protected readonly acceptedDoc = computed(() => `{
  "ticketId": <number>,
  "ticketCode": "SUP-<number>",
  "status": "New",
  "trackingUrl": "<FrontendBaseUrl>/tickets/SUP-<number>"
}`);

  constructor() {
    usePage({ section: 'Connect', title: 'HRMS API & Kit', action: { label: 'Send test issue', icon: 'send', run: () => this.openTest() } });
    this.form.controls.projectCode.valueChanges.subscribe(v => this.formProject.set(v));
    const wantsTest = !!inject(ActivatedRoute).snapshot.queryParamMap.get('test');
    void this.load().then(() => { if (wantsTest) this.openTest(); });
  }

  private async load(): Promise<void> {
    try { this.projects.set(await this.api.projects()); }
    catch (e) { this.toast.error('Could not load projects', e); }
    finally { this.loading.set(false); }
  }

  protected openTest(): void {
    const first = this.projects()[0];
    if (!first) { this.toast.info('Register a project first', 'Issues are rejected unless the projectCode exists in Project Master.'); return; }
    this.result.set(null);
    this.form.reset({ projectCode: first.projectCode, moduleName: '', routePath: '', pageUrl: '', description: '', reporterEmail: '', reporterRole: '' });
    this.formProject.set(first.projectCode);
    this.testOpen.set(true);
  }

  protected async submitTest(): Promise<void> {
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const base = this.projects().find(p => p.projectCode === v.projectCode)?.baseUrl ?? '';
    const route = v.routePath.trim() || null;
    this.sending.set(true);
    try {
      const r = await this.api.submitIssue({
        projectCode: v.projectCode, moduleName: v.moduleName.trim() || null, routePath: route,
        pageUrl: v.pageUrl.trim() || (route && base ? base.replace(/\/$/, '') + route : null),
        description: v.description.trim(), reporterEmail: v.reporterEmail.trim() || null, reporterRole: v.reporterRole.trim() || null
      });
      this.result.set(r);
      this.toast.success(`Ticket ${r.ticketCode} created`, 'Triage has been queued.');
      void this.status.refresh();
    } catch (e) {
      this.toast.error('Issue was rejected', e);
    } finally {
      this.sending.set(false);
    }
  }

  protected async copy(text: string, what: string): Promise<void> {
    try { await navigator.clipboard.writeText(text); this.toast.success(`${what} copied`); }
    catch { this.toast.error('Could not access the clipboard'); }
  }
}
