import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { Project, ProjectApiKey, ProjectUpsert } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { DrawerComponent } from '../../shared/drawer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { SnippetViewerComponent } from '../../shared/snippet-viewer.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';

type SnippetTab = 'curl' | 'fetch' | 'angular' | 'csharp';

@Component({
  selector: 'app-projects-page',
  imports: [ReactiveFormsModule, RouterLink, DrawerComponent, EmptyStateComponent, IconComponent, SkeletonComponent, SnippetViewerComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Projects &amp; Chatbot APIs</h1>
        <p>Create isolated AI chatbot endpoints per product or workspace. Each project gets its own API key, strictness threshold, visual settings, and REST/SSE routes.</p>
      </div>

      <div class="card">
        @if (loading()) {
          <app-skeleton [rows]="4" />
        } @else if (projects().length === 0) {
          <app-empty-state icon="layers" title="Create your first chatbot project"
            description="Register a project slug to instantly generate dedicated /chat and /chat/stream API endpoints with an encrypted API key.">
            <button type="button" class="btn btn-primary" (click)="openCreate()"><app-icon name="plus" /> New Project</button>
          </app-empty-state>
        } @else {
          <div class="card-header">
            <div>
              <div class="card-title">Registered Chatbot Projects</div>
              <div class="card-subtitle tnum">{{ projects().length }} total · {{ activeCount() }} active</div>
            </div>
          </div>
          <div class="table-wrap">
            <table class="table">
              <thead>
                <tr>
                  <th>Project</th>
                  <th>Endpoint Slug</th>
                  <th>Model &amp; Mode</th>
                  <th>Grounding</th>
                  <th class="tnum">KB</th>
                  <th>Status</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (p of projects(); track p.projectId) {
                  <tr>
                    <td class="fill">
                      <div class="cell-title">{{ p.projectName }}</div>
                      @if (p.description) { <div class="cell-sub truncate" [title]="p.description">{{ p.description }}</div> }
                      <div class="cell-sub xs muted">Updated {{ p.updatedAt | timeAgo }}</div>
                    </td>
                    <td>
                      <div class="code-chip">{{ p.projectCode }}</div>
                      <div class="cell-sub mono xs">{{ p.projectApiKeyPrefix }}</div>
                    </td>
                    <td>
                      <div class="mono small">{{ p.defaultModel || 'Global default' }}</div>
                      <div class="cell-sub"><span class="pill accent">{{ p.defaultAnalysisMode }}</span></div>
                    </td>
                    <td class="tnum small">
                      <div>Min {{ p.strictnessThreshold.toFixed(2) }}</div>
                      <div class="xs muted">Visuals {{ p.includeVisualExamples ? 'On' : 'Off' }}</div>
                    </td>
                    <td class="tnum small">
                      <a routerLink="/knowledge" [queryParams]="{ project: p.projectId }">{{ p.documentCount }} {{ p.documentCount === 1 ? 'doc' : 'docs' }}</a>
                      <div class="xs muted">{{ p.imageCount }} imgs · {{ p.chatSessionCount }} chats</div>
                    </td>
                    <td>
                      @if (p.isActive) { <span class="pill success"><span class="dot"></span>Active</span> }
                      @else { <span class="pill"><span class="dot"></span>Inactive</span> }
                    </td>
                    <td class="actions">
                      <div class="proj-row-actions">
                        <button type="button" class="btn btn-tonal btn-sm" (click)="openApiDrawer(p)">
                          <app-icon name="code" [size]="13" /> API &amp; Key
                        </button>
                        <a class="btn btn-secondary btn-sm" [routerLink]="['/playground', p.projectCode]">
                          <app-icon name="messageSquare" [size]="13" /> Chat
                        </a>
                        <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="openEdit(p)" aria-label="Edit project"><app-icon name="pencil" /></button>
                        <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="remove(p)" aria-label="Delete project"><app-icon name="trash" /></button>
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </div>
    </div>

    <!-- Create / Edit Project Drawer -->
    <app-drawer [open]="drawerOpen()" [width]="580" [title]="editing() ? 'Edit ' + editing()!.projectName : 'New Chatbot Project'"
                subtitle="Configure the URL slug, model defaults, zero-hallucination strictness, and visual SOP examples."
                (closed)="drawerOpen.set(false)">
      <form [formGroup]="form" (ngSubmit)="save()" id="projectForm" class="stack lg">
        <div class="grid-2">
          <div class="field">
            <label class="label" for="p-code">Project Slug (Code)</label>
            <input id="p-code" class="input mono" formControlName="projectCode" placeholder="e.g. hrms-portal" [class.invalid]="bad('projectCode')" />
            @if (bad('projectCode')) { <span class="field-error">Letters, digits, '-' or '_' only (max 80).</span> }
            @else { <span class="hint">Used in <span class="mono">/api/v1/projects/{{ (form.controls.projectCode.value || 'slug').toLowerCase() }}/chat</span></span> }
          </div>
          <div class="field">
            <label class="label" for="p-name">Project Name</label>
            <input id="p-name" class="input" formControlName="projectName" placeholder="e.g. Enterprise HRMS" [class.invalid]="bad('projectName')" />
            @if (bad('projectName')) { <span class="field-error">Project name is required.</span> }
          </div>
        </div>

        <div class="field">
          <label class="label" for="p-desc">Description <span class="opt">(optional)</span></label>
          <textarea id="p-desc" class="textarea" rows="2" formControlName="description" placeholder="What SOPs, BRDs, or product guides this chatbot answers."></textarea>
        </div>

        <div class="grid-2">
          <div class="field">
            <label class="label" for="p-model">Default Model Override <span class="opt">(optional)</span></label>
            <select id="p-model" class="select" formControlName="defaultModel">
              <option value="">Inherit global AI settings</option>
              @for (m of chatModels(); track m.modelId) {
                <option [value]="m.modelId">{{ m.displayName }} ({{ m.tierSummary }})</option>
              }
            </select>
          </div>
          <div class="field">
            <label class="label" for="p-mode">Default Analysis Mode</label>
            <select id="p-mode" class="select" formControlName="defaultAnalysisMode">
              <option value="Fast">Fast (Flash-Lite)</option>
              <option value="Balanced">Balanced (3.8 Flash)</option>
              <option value="Deep">Deep Analysis (4 Hydrogen)</option>
              <option value="StrictVisual">Precision &amp; Visual (4 Neon)</option>
            </select>
          </div>
        </div>

        <div class="field">
          <div class="row between">
            <label class="label" for="p-strict">Zero-Hallucination Strictness Threshold</label>
            <span class="code-chip tnum">{{ form.controls.strictnessThreshold.value.toFixed(2) }}</span>
          </div>
          <input id="p-strict" type="range" min="0.40" max="0.80" step="0.01" formControlName="strictnessThreshold" />
          <span class="hint">Higher values refuse borderline matches more aggressively before calling Gemini (recommended: 0.55).</span>
        </div>

        <div class="grid-2">
          <label class="switch">
            <input type="checkbox" formControlName="includeVisualExamples" />
            <span class="track"></span>
            <span>Include visual SOP/BRD figures</span>
          </label>
          <label class="switch">
            <input type="checkbox" formControlName="isActive" />
            <span class="track"></span>
            <span>{{ form.controls.isActive.value ? 'Active — API enabled' : 'Inactive' }}</span>
          </label>
        </div>
      </form>
      <ng-container drawer-footer>
        <button type="button" class="btn btn-secondary" (click)="drawerOpen.set(false)">Cancel</button>
        <button type="submit" form="projectForm" class="btn btn-primary" [disabled]="saving()">
          @if (saving()) { <span class="spinner"></span> } {{ editing() ? 'Save Changes' : 'Create Project' }}
        </button>
      </ng-container>
    </app-drawer>

    <!-- Per-Project API Endpoint & SDK Drawer -->
    <app-drawer [open]="!!apiTarget()" [width]="680" [title]="'API & Integration · ' + (apiTarget()?.projectName ?? '')"
                [subtitle]="'Slug: ' + (apiTarget()?.projectCode ?? '')" (closed)="apiTarget.set(null)">
      @if (apiTarget(); as p) {
        <div class="stack lg">
          <section class="endpoint-box">
            <div class="section-label" style="margin-bottom:8px">Generated Endpoints</div>
            <div class="ep-list">
              <div class="ep-row">
                <span class="pill accent">POST</span>
                <code class="grow truncate" [title]="api.chatEndpoint(p.projectCode)">{{ api.chatEndpoint(p.projectCode) }}</code>
                <button type="button" class="btn btn-ghost btn-sm" (click)="copyText(api.chatEndpoint(p.projectCode), 'Chat endpoint')">Copy</button>
              </div>
              <div class="ep-row">
                <span class="pill indigo">POST SSE</span>
                <code class="grow truncate" [title]="api.chatStreamEndpoint(p.projectCode)">{{ api.chatStreamEndpoint(p.projectCode) }}</code>
                <button type="button" class="btn btn-ghost btn-sm" (click)="copyText(api.chatStreamEndpoint(p.projectCode), 'Stream endpoint')">Copy</button>
              </div>
              <div class="ep-row">
                <span class="pill success">GET</span>
                <code class="grow truncate" [title]="api.healthEndpoint(p.projectCode)">{{ api.healthEndpoint(p.projectCode) }}</code>
                <button type="button" class="btn btn-ghost btn-sm" (click)="copyText(api.healthEndpoint(p.projectCode), 'Health endpoint')">Copy</button>
              </div>
            </div>
          </section>

          <section class="endpoint-box">
            <div class="row between" style="margin-bottom:8px">
              <span class="section-label">Project API Key (X-Project-Api-Key)</span>
              <div class="row" style="gap:6px">
                <button type="button" class="btn btn-secondary btn-sm" (click)="toggleKeyReveal(p)" [disabled]="loadingKey()">
                  <app-icon [name]="revealedKey() ? 'eyeOff' : 'eye'" [size]="13" />
                  {{ revealedKey() ? 'Hide' : 'Reveal Key' }}
                </button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="copyActiveKey(p)">
                  <app-icon name="copy" [size]="13" /> Copy Key
                </button>
                <button type="button" class="btn btn-danger btn-sm" (click)="rotateKey(p)" [disabled]="rotatingKey()">
                  <app-icon name="refresh" [size]="13" /> Rotate
                </button>
              </div>
            </div>
            <div class="code-block mono">
              {{ revealedKey() || (p.projectApiKeyPrefix + '••••••••••••••••••••••') }}
            </div>
            <div class="hint" style="margin-top:6px">Send in request header <span class="mono">X-Project-Api-Key</span>. Stored hashed (SHA-256) and DPAPI-encrypted.</div>
          </section>

          <section>
            <div class="row between" style="margin-bottom:10px">
              <span class="section-label">Integration Snippets</span>
              <div class="tabs">
                <button type="button" class="tab" [class.active]="snippetTab() === 'curl'" (click)="snippetTab.set('curl')">cURL</button>
                <button type="button" class="tab" [class.active]="snippetTab() === 'fetch'" (click)="snippetTab.set('fetch')">JS Fetch (Stream)</button>
                <button type="button" class="tab" [class.active]="snippetTab() === 'angular'" (click)="snippetTab.set('angular')">Angular Service</button>
                <button type="button" class="tab" [class.active]="snippetTab() === 'csharp'" (click)="snippetTab.set('csharp')">C# HttpClient</button>
              </div>
            </div>
            <app-snippet-viewer [label]="snippetLabel()" [code]="activeSnippet()" />
          </section>
        </div>
      }
      <ng-container drawer-footer>
        @if (apiTarget(); as p) {
          <button type="button" class="btn btn-secondary" (click)="syncVectors(p)" [disabled]="syncingVectors()">
            @if (syncingVectors()) { <span class="spinner"></span> } @else { <app-icon name="database" [size]="14" /> }
            Sync Qdrant Vectors
          </button>
          <a class="btn btn-primary" [routerLink]="['/playground', p.projectCode]" (click)="apiTarget.set(null)">
            <app-icon name="messageSquare" [size]="14" /> Test in Playground
          </a>
        }
      </ng-container>
    </app-drawer>
  `,
  styles: [`
    .proj-row-actions { display: inline-flex; align-items: center; gap: 6px; }
    .endpoint-box { padding: 14px; border-radius: var(--r-md); border: 1px solid var(--border); background: var(--subtle); }
    .ep-list { display: flex; flex-direction: column; gap: 8px; }
    .ep-row { display: flex; align-items: center; gap: 8px; padding: 8px 10px; border-radius: var(--r-sm); background: var(--surface); border: 1px solid var(--border); }
    .ep-row code { font-size: 12px; color: var(--ink); }
  `]
})
export class ProjectsPageComponent {
  protected readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(FormBuilder);
  protected readonly status = inject(SetupStatusService);

  protected readonly projects = signal<Project[]>([]);
  protected readonly loading = signal(true);
  protected readonly drawerOpen = signal(false);
  protected readonly editing = signal<Project | null>(null);
  protected readonly saving = signal(false);
  protected readonly submitted = signal(false);
  protected readonly activeCount = computed(() => this.projects().filter(p => p.isActive).length);
  protected readonly chatModels = computed(() => (this.status.aiSettings()?.availableModels ?? []).filter(m => !m.isEmbedding));

  protected readonly apiTarget = signal<Project | null>(null);
  protected readonly revealedKey = signal<string | null>(null);
  protected readonly loadingKey = signal(false);
  protected readonly rotatingKey = signal(false);
  protected readonly syncingVectors = signal(false);
  protected readonly snippetTab = signal<SnippetTab>('curl');

  protected readonly form = this.fb.nonNullable.group({
    projectCode: ['', [Validators.required, Validators.maxLength(80), Validators.pattern(/^[A-Za-z0-9_-]+$/)]],
    projectName: ['', [Validators.required, Validators.maxLength(200)]],
    description: [''],
    defaultModel: [''],
    defaultAnalysisMode: ['Balanced'],
    strictnessThreshold: [0.55],
    includeVisualExamples: [true],
    isActive: [true]
  });

  constructor() {
    usePage({ section: 'Workspace', title: 'Projects & APIs', action: { label: 'New Project', icon: 'plus', run: () => this.openCreate() } });
    void this.load();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('new')) this.openCreate();
  }

  private async load(): Promise<void> {
    try {
      this.projects.set(await this.api.projects());
    } catch (e) {
      this.toast.error('Could not load projects', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected bad(name: keyof typeof this.form.controls): boolean {
    const c = this.form.controls[name];
    return c.invalid && (c.touched || this.submitted());
  }

  protected openCreate(): void {
    this.editing.set(null);
    this.submitted.set(false);
    this.form.reset({
      projectCode: '',
      projectName: '',
      description: '',
      defaultModel: '',
      defaultAnalysisMode: 'Balanced',
      strictnessThreshold: 0.55,
      includeVisualExamples: true,
      isActive: true
    });
    this.drawerOpen.set(true);
  }

  protected openEdit(p: Project): void {
    this.editing.set(p);
    this.submitted.set(false);
    this.form.reset({
      projectCode: p.projectCode,
      projectName: p.projectName,
      description: p.description ?? '',
      defaultModel: p.defaultModel ?? '',
      defaultAnalysisMode: p.defaultAnalysisMode,
      strictnessThreshold: p.strictnessThreshold,
      includeVisualExamples: p.includeVisualExamples,
      isActive: p.isActive
    });
    this.drawerOpen.set(true);
  }

  protected async save(): Promise<void> {
    this.submitted.set(true);
    if (this.form.invalid || this.saving()) return;
    this.saving.set(true);
    const v = this.form.getRawValue();
    const body: ProjectUpsert = {
      projectCode: v.projectCode.trim().toLowerCase(),
      projectName: v.projectName.trim(),
      description: v.description.trim() || null,
      defaultModel: v.defaultModel || null,
      defaultAnalysisMode: v.defaultAnalysisMode,
      strictnessThreshold: Number(v.strictnessThreshold),
      includeVisualExamples: v.includeVisualExamples,
      isActive: v.isActive
    };
    try {
      const target = this.editing();
      if (target) {
        await this.api.updateProject(target.projectId, body);
        this.toast.success('Project updated', body.projectName);
        this.drawerOpen.set(false);
        await this.load();
      } else {
        const res = await this.api.createProject(body);
        this.toast.success('Project created', `${res.project.projectName} (${res.project.projectCode})`);
        this.drawerOpen.set(false);
        await this.load();
        this.apiTarget.set(res.project);
        this.revealedKey.set(res.apiKey);
      }
      void this.status.refresh();
    } catch (e) {
      this.toast.error('Could not save project', e);
    } finally {
      this.saving.set(false);
    }
  }

  protected async remove(p: Project): Promise<void> {
    const ok = await this.confirm.ask({
      title: `Delete ${p.projectName}?`,
      message: 'This permanently deletes its indexed documents, visual figures, and chat history.',
      confirmLabel: 'Delete Project',
      danger: true
    });
    if (!ok) return;
    try {
      await this.api.deleteProject(p.projectId);
      this.toast.success('Project deleted', p.projectName);
      if (this.apiTarget()?.projectId === p.projectId) this.apiTarget.set(null);
      await this.load();
      void this.status.refresh();
    } catch (e) {
      this.toast.error('Could not delete project', e);
    }
  }

  protected openApiDrawer(p: Project): void {
    this.apiTarget.set(p);
    this.revealedKey.set(null);
  }

  protected async toggleKeyReveal(p: Project): Promise<void> {
    if (this.revealedKey()) { this.revealedKey.set(null); return; }
    this.loadingKey.set(true);
    try {
      const res: ProjectApiKey = await this.api.projectApiKey(p.projectId);
      this.revealedKey.set(res.apiKey);
    } catch (e) {
      this.toast.error('Could not reveal API key', e);
    } finally {
      this.loadingKey.set(false);
    }
  }

  protected async copyActiveKey(p: Project): Promise<void> {
    try {
      const key = this.revealedKey() ?? (await this.api.projectApiKey(p.projectId)).apiKey;
      this.revealedKey.set(key);
      await navigator.clipboard.writeText(key);
      this.toast.success('Project API key copied');
    } catch (e) {
      this.toast.error('Could not copy API key', e);
    }
  }

  protected async rotateKey(p: Project): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Rotate Project API Key?',
      message: `Existing clients using ${p.projectApiKeyPrefix} will immediately receive 401 Unauthorized until updated with the new key.`,
      confirmLabel: 'Rotate Key',
      danger: true
    });
    if (!ok) return;
    this.rotatingKey.set(true);
    try {
      const res = await this.api.rotateProjectApiKey(p.projectId);
      this.revealedKey.set(res.apiKey);
      this.toast.success('API key rotated', res.apiKeyPrefix);
      await this.load();
    } catch (e) {
      this.toast.error('Could not rotate API key', e);
    } finally {
      this.rotatingKey.set(false);
    }
  }

  protected async syncVectors(p: Project): Promise<void> {
    this.syncingVectors.set(true);
    try {
      const res = await this.api.syncProjectVectors(p.projectId);
      this.toast.success('Qdrant synced', `${res.syncedChunks} chunks (${res.geminiChunks} Gemini + ${res.mockOnlyChunks} mock)`);
    } catch (e) {
      this.toast.error('Qdrant sync failed', e);
    } finally {
      this.syncingVectors.set(false);
    }
  }

  protected async copyText(text: string, label: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.toast.success(`${label} copied`);
    } catch {
      this.toast.error('Clipboard unavailable');
    }
  }

  protected snippetLabel(): string {
    return { curl: 'bash · cURL', fetch: 'typescript · Fetch SSE', angular: 'typescript · Angular HttpClient', csharp: 'csharp · HttpClient' }[this.snippetTab()];
  }

  protected activeSnippet(): string {
    const p = this.apiTarget();
    if (!p) return '';
    const key = this.revealedKey() ?? '<YOUR_PROJECT_API_KEY>';
    const chatUrl = this.api.chatEndpoint(p.projectCode);
    const streamUrl = this.api.chatStreamEndpoint(p.projectCode);

    switch (this.snippetTab()) {
      case 'curl':
        return `curl -X POST "${chatUrl}" \\\n  -H "Content-Type: application/json" \\\n  -H "X-Project-Api-Key: ${key}" \\\n  -d '{"question":"How do I complete the approval workflow?","analysisMode":"${p.defaultAnalysisMode}","includeImages":true}'`;
      case 'fetch':
        return `const res = await fetch("${streamUrl}", {\n  method: "POST",\n  headers: {\n    "Content-Type": "application/json",\n    "X-Project-Api-Key": "${key}"\n  },\n  body: JSON.stringify({\n    question: "Walk me through the workflow steps",\n    analysisMode: "${p.defaultAnalysisMode}",\n    includeImages: true\n  })\n});\n\nconst reader = res.body!.getReader();\nconst decoder = new TextDecoder();\nwhile (true) {\n  const { value, done } = await reader.read();\n  if (done) break;\n  console.log(decoder.decode(value));\n}`;
      case 'angular':
        return `askChatbot(question: string, sessionId?: string) {\n  return this.http.post<ChatResponse>("${chatUrl}", {\n    question,\n    sessionId,\n    analysisMode: "${p.defaultAnalysisMode}",\n    includeImages: true\n  }, {\n    headers: { "X-Project-Api-Key": "${key}" }\n  });\n}`;
      case 'csharp':
        return `using var req = new HttpRequestMessage(HttpMethod.Post, "${chatUrl}");\nreq.Headers.Add("X-Project-Api-Key", "${key}");\nreq.Content = JsonContent.Create(new {\n    question = "What are the documented steps?",\n    analysisMode = "${p.defaultAnalysisMode}",\n    includeImages = true\n});\nusing var res = await httpClient.SendAsync(req);\nres.EnsureSuccessStatusCode();\nvar reply = await res.Content.ReadFromJsonAsync<ChatResponse>();`;
    }
  }
}
