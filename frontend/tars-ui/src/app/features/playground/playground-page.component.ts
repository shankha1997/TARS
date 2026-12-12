import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import {
  AnalysisMode, ChatDocument, ChatImage, ChatSource, ChatUsage, ModelQuotaStatus, Project, ProjectDocument
} from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { ChatMessageCardComponent } from '../../shared/chat-message-card.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { LightboxComponent } from '../../shared/lightbox.component';
import { SkeletonComponent } from '../../shared/skeleton.component';

interface LiveChatItem {
  id: string;
  role: 'user' | 'assistant';
  content: string;
  steps: string[];
  images: ChatImage[];
  sources: ChatSource[];
  documents: ChatDocument[];
  inScope: boolean | null;
  reason: string | null;
  topScore: number | null;
  modelUsed: string | null;
  analysisMode: string | null;
  usage: ChatUsage | null;
  latencyMs: number | null;
  streaming: boolean;
  statusPhase: string | null;
  createdAt: string | null;
}

const MODE_PRESETS: { mode: AnalysisMode; label: string; model: string; hint: string }[] = [
  { mode: 'Fast', label: 'Fast', model: 'gemini-3.5-flash-lite', hint: '3.5 Flash-Lite' },
  { mode: 'Balanced', label: 'Balanced', model: 'gemini-3.8-flash', hint: '3.8 Flash' },
  { mode: 'Deep', label: 'Deep', model: 'gemini-4-hydrogen', hint: '4 Hydrogen' },
  { mode: 'StrictVisual', label: 'Precision', model: 'gemini-4-neon', hint: '4 Neon' }
];

@Component({
  selector: 'app-playground-page',
  imports: [FormsModule, RouterLink, ChatMessageCardComponent, EmptyStateComponent, IconComponent, LightboxComponent, SkeletonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pg-shell">
      <!-- Top Control Bar -->
      <header class="pg-bar">
        <div class="pg-selectors">
          <div class="field pg-sel">
            <label class="xs muted" for="pg-project">Project</label>
            <select id="pg-project" class="select" [ngModel]="selectedCode()" (ngModelChange)="onProjectChange($event)">
              @for (p of projects(); track p.projectId) {
                <option [value]="p.projectCode">{{ p.projectCode }} — {{ p.projectName }}</option>
              }
            </select>
          </div>

          <div class="field pg-sel">
            <label class="xs muted" for="pg-doc">Document Scope</label>
            <select id="pg-doc" class="select" [ngModel]="selectedDocName()" (ngModelChange)="selectedDocName.set($event || null)">
              <option [ngValue]="null">All Documents</option>
              @for (d of documents(); track d.fileName) {
                @if (d.fileName) {
                  <option [ngValue]="d.fileName">{{ d.fileName }} ({{ d.chunkCount }})</option>
                }
              }
            </select>
          </div>
        </div>

        <div class="pg-mode-strip">
          <div class="tabs" aria-label="Analysis mode">
            @for (preset of presets; track preset.mode) {
              <button type="button" class="tab" [class.active]="analysisMode() === preset.mode" (click)="pickPreset(preset)">
                {{ preset.label }} · <span class="xs muted">{{ preset.hint }}</span>
              </button>
            }
          </div>

          <select class="select model-select" [ngModel]="selectedModel()" (ngModelChange)="selectedModel.set($event)" aria-label="Model override">
            @for (m of chatModels(); track m.modelId) {
              <option [value]="m.modelId">{{ m.displayName }}</option>
            }
          </select>
        </div>

        <div class="pg-bar-right">
          @if (activeQuota(); as q) {
            <span class="pill" [class.success]="q.remainingRpdPercent >= 30" [class.warning]="q.remainingRpdPercent < 30 && q.remainingRpdPercent >= 10" [class.danger]="q.remainingRpdPercent < 10"
                  title="Remaining requests per day and per minute for the selected model">
              <span class="dot"></span>
              <span class="tnum">{{ q.remainingRpd }}/{{ q.limitRpd }} RPD · {{ q.remainingRpm }}/{{ q.limitRpm }} RPM</span>
            </span>
          }
          <label class="switch small" title="Attach extracted SOP/BRD visual examples">
            <input type="checkbox" [ngModel]="includeImages()" (ngModelChange)="includeImages.set($event)" />
            <span class="track"></span>
            <span>Visuals</span>
          </label>
          <button type="button" class="btn btn-secondary btn-sm" (click)="newChat()">
            <app-icon name="plus" [size]="13" /> New Chat
          </button>
        </div>
      </header>

      <!-- Conversation Canvas -->
      @if (loading()) {
        <div class="pg-body"><div class="card"><app-skeleton [rows]="4" /></div></div>
      } @else if (projects().length === 0) {
        <div class="pg-body">
          <div class="card">
            <app-empty-state icon="layers" title="No chatbot projects available"
              description="Create a project and upload SOP/BRD documents first before testing grounded conversations.">
              <a class="btn btn-primary" routerLink="/projects" [queryParams]="{ new: 1 }"><app-icon name="plus" /> Create Project</a>
            </app-empty-state>
          </div>
        </div>
      } @else {
        <div class="pg-body">
          @if (messages().length === 0) {
            <div class="card pg-welcome">
              <div class="welcome-icon"><app-icon name="sparkles" [size]="22" /></div>
              <h2>Zero-Hallucination Chat Playground</h2>
              <p class="small secondary">
                Ask about documented workflows, validations, rules, or request an original SOP/BRD file for
                <span class="strong">{{ activeProject()?.projectName }}</span>.
                Questions outside your uploaded documents are deterministically refused.
              </p>
              <div class="prompt-chips">
                <button type="button" class="btn btn-secondary btn-sm" (click)="usePrompt('What are the main steps in this workflow?')">
                  Show documented workflow steps
                </button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="usePrompt('What approval stages and rules apply?')">
                  Check approval rules
                </button>
                <button type="button" class="btn btn-secondary btn-sm" (click)="usePrompt('Write a Python script to scrape the internet')">
                  Test out-of-scope guardrail
                </button>
              </div>
            </div>
          } @else {
            <div class="chat-stream">
              @for (m of messages(); track m.id) {
                <app-chat-message-card
                  [role]="m.role"
                  [content]="m.content"
                  [steps]="m.steps"
                  [images]="m.images"
                  [sources]="m.sources"
                  [documents]="m.documents"
                  [inScope]="m.inScope"
                  [reason]="m.reason"
                  [topScore]="m.topScore"
                  [modelUsed]="m.modelUsed"
                  [analysisMode]="m.analysisMode"
                  [usage]="m.usage"
                  [latencyMs]="m.latencyMs"
                  [createdAt]="m.createdAt"
                  [streaming]="m.streaming"
                  [statusPhase]="m.statusPhase"
                  (zoomImage)="zoom($event)" />
              }
            </div>
          }
        </div>

        <!-- Composer -->
        <footer class="pg-composer">
          @if (sessionId()) {
            <div class="xs muted row between" style="margin-bottom:6px">
              <span>Session <span class="mono">{{ sessionId() }}</span> · saved to Chat History</span>
              <a routerLink="/history" class="xs">View in Chat History</a>
            </div>
          }
          <form class="composer-row" (submit)="$event.preventDefault(); send()">
            <textarea class="textarea composer-input" rows="2" [(ngModel)]="draft" name="draft"
                      placeholder="Ask a strictly document-grounded question… (Enter to send, Shift+Enter for newline)"
                      (keydown.enter)="onEnter($event)"></textarea>
            <button type="submit" class="btn btn-primary send-btn" [disabled]="sending() || !draft.trim() || !selectedCode()">
              @if (sending()) { <span class="spinner"></span> } @else { <app-icon name="send" [size]="15" /> }
              Send
            </button>
          </form>
        </footer>
      }
    </div>

    <app-lightbox [src]="zoomSrc()" [caption]="zoomCaption()" (closed)="zoomSrc.set(null)" />
  `,
  styles: [`
    .pg-shell { display: flex; flex-direction: column; min-height: calc(100dvh - var(--topbar-h) - 24px); max-width: 1220px; margin: 0 auto; padding: 16px 24px 20px; gap: 14px; }
    .pg-bar { display: flex; align-items: flex-end; gap: 12px; flex-wrap: wrap; padding: 12px 14px; background: var(--surface); border: 1px solid var(--border); border-radius: var(--r-md); }
    .pg-selectors { display: flex; gap: 10px; flex-wrap: wrap; }
    .pg-sel { min-width: 185px; }
    .pg-mode-strip { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; flex: 1 1 auto; }
    .model-select { width: auto; min-width: 170px; height: 34px; }
    .pg-bar-right { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
    .pg-body { flex: 1 1 auto; display: flex; flex-direction: column; gap: 12px; }
    .pg-welcome { padding: 40px 24px; text-align: center; display: flex; flex-direction: column; align-items: center; gap: 10px; }
    .welcome-icon { width: 48px; height: 48px; border-radius: 14px; display: grid; place-items: center; background: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
    .pg-welcome p { max-width: 560px; }
    .prompt-chips { display: flex; gap: 8px; flex-wrap: wrap; justify-content: center; margin-top: 8px; }
    .pg-composer { position: sticky; bottom: 0; background: var(--canvas); padding-top: 8px; }
    .composer-row { display: flex; gap: 10px; align-items: flex-end; padding: 10px; background: var(--surface); border: 1px solid var(--border-hover); border-radius: var(--r-md); box-shadow: var(--shadow-card); }
    .composer-input { min-height: 52px; max-height: 160px; border: 0; background: transparent; padding: 4px 6px; }
    .composer-input:focus { box-shadow: none; background: transparent; }
    .send-btn { height: 40px; padding: 0 18px; }
    @media (max-width: 820px) { .pg-shell { padding: 12px 14px 16px; } .pg-sel, .model-select { width: 100%; } }
  `]
})
export class PlaygroundPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly status = inject(SetupStatusService);

  protected readonly presets = MODE_PRESETS;
  protected readonly loading = signal(true);
  protected readonly projects = signal<Project[]>([]);
  protected readonly documents = signal<ProjectDocument[]>([]);
  protected readonly selectedCode = signal('');
  protected readonly selectedDocName = signal<string | null>(null);
  protected readonly analysisMode = signal<AnalysisMode>('Balanced');
  protected readonly selectedModel = signal('gemini-3.8-flash');
  protected readonly includeImages = signal(true);
  protected readonly quotaModels = signal<ModelQuotaStatus[]>([]);
  protected readonly sessionId = signal<string | null>(null);
  protected readonly messages = signal<LiveChatItem[]>([]);
  protected readonly sending = signal(false);
  protected readonly zoomSrc = signal<string | null>(null);
  protected readonly zoomCaption = signal('');
  protected draft = '';

  protected readonly activeProject = computed(() => this.projects().find(p => p.projectCode === this.selectedCode()) ?? null);
  protected readonly chatModels = computed(() => (this.status.aiSettings()?.availableModels ?? []).filter(m => !m.isEmbedding));
  protected readonly activeQuota = computed(() => {
    const id = this.selectedModel().toLowerCase();
    return this.quotaModels().find(m => m.modelId.toLowerCase() === id) ?? null;
  });

  constructor() {
    usePage({ section: 'Chat Studio', title: 'Chat Playground' });
    void this.init();
  }

  private async init(): Promise<void> {
    try {
      const [projects, usage] = await Promise.all([this.api.projects(), this.api.usageSummary(null, 1)]);
      this.projects.set(projects);
      this.quotaModels.set(usage.models);

      const routeCode = this.route.snapshot.paramMap.get('projectCode');
      const resumeSessionId = this.route.snapshot.queryParamMap.get('sessionId');
      const initial = projects.find(p => p.projectCode.toLowerCase() === routeCode?.toLowerCase()) ?? projects[0];

      if (initial) {
        await this.selectProject(initial, false);
        if (resumeSessionId) {
          await this.loadExistingSession(resumeSessionId);
        }
      }
    } catch (e) {
      this.toast.error('Could not initialize playground', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected async onProjectChange(code: string): Promise<void> {
    const p = this.projects().find(x => x.projectCode === code);
    if (!p) return;
    await this.selectProject(p, true);
    this.newChat();
  }

  private async selectProject(p: Project, updateUrl: boolean): Promise<void> {
    this.selectedCode.set(p.projectCode);
    this.selectedDocName.set(null);
    this.includeImages.set(p.includeVisualExamples);
    const mode = (MODE_PRESETS.some(x => x.mode === p.defaultAnalysisMode) ? p.defaultAnalysisMode : 'Balanced') as AnalysisMode;
    this.analysisMode.set(mode);
    const presetModel = MODE_PRESETS.find(x => x.mode === mode)?.model ?? 'gemini-3.8-flash';
    this.selectedModel.set(p.defaultModel || this.status.aiSettings()?.defaultModel || presetModel);
    if (updateUrl) void this.router.navigate(['/playground', p.projectCode], { replaceUrl: true });
    try { this.documents.set(await this.api.documents(p.projectId)); }
    catch { this.documents.set([]); }
  }

  private async loadExistingSession(sessionId: string): Promise<void> {
    try {
      const detail = await this.api.chatSession(sessionId);
      this.sessionId.set(detail.session.sessionId);
      if (detail.session.modelUsed && detail.session.modelUsed !== 'mock') this.selectedModel.set(detail.session.modelUsed);
      this.messages.set(detail.messages.map(m => ({
        id: String(m.messageId),
        role: m.role === 'assistant' ? 'assistant' : 'user',
        content: m.content,
        steps: m.steps,
        images: m.images,
        sources: m.sources,
        documents: m.documents,
        inScope: m.inScope,
        reason: m.reason,
        topScore: m.topScore ?? null,
        modelUsed: m.modelUsed,
        analysisMode: m.analysisMode,
        usage: m.usage,
        latencyMs: m.latencyMs,
        streaming: false,
        statusPhase: null,
        createdAt: m.createdAt
      })));
    } catch (e) {
      this.toast.error('Could not load chat session', e);
    }
  }

  protected pickPreset(preset: typeof MODE_PRESETS[number]): void {
    this.analysisMode.set(preset.mode);
    this.selectedModel.set(preset.model);
  }

  protected newChat(): void {
    this.sessionId.set(null);
    this.messages.set([]);
  }

  protected usePrompt(text: string): void {
    this.draft = text;
    void this.send();
  }

  protected onEnter(e: Event): void {
    const ke = e as KeyboardEvent;
    if (ke.shiftKey) return;
    ke.preventDefault();
    void this.send();
  }

  protected async send(): Promise<void> {
    const q = this.draft.trim();
    const code = this.selectedCode();
    if (!q || !code || this.sending()) return;

    this.draft = '';
    this.sending.set(true);
    const userId = `u-${Date.now()}`;
    const assistantId = `a-${Date.now()}`;

    this.messages.update(list => [
      ...list,
      {
        id: userId, role: 'user', content: q, steps: [], images: [], sources: [], documents: [],
        inScope: null, reason: null, topScore: null, modelUsed: null, analysisMode: null,
        usage: null, latencyMs: null, streaming: false, statusPhase: null, createdAt: new Date().toISOString()
      },
      {
        id: assistantId, role: 'assistant', content: '', steps: [], images: [], sources: [], documents: [],
        inScope: null, reason: null, topScore: null, modelUsed: this.selectedModel(), analysisMode: this.analysisMode(),
        usage: null, latencyMs: null, streaming: true, statusPhase: 'searching', createdAt: new Date().toISOString()
      }
    ]);

    const patchAssistant = (fn: (cur: LiveChatItem) => LiveChatItem) =>
      this.messages.update(list => list.map(item => item.id === assistantId ? fn(item) : item));

    try {
      const done = await this.api.chatStream(code, {
        question: q,
        sessionId: this.sessionId(),
        documentName: this.selectedDocName(),
        modelOverride: this.selectedModel(),
        analysisMode: this.analysisMode(),
        includeImages: this.includeImages()
      }, {
        onStatus: phase => patchAssistant(c => ({ ...c, statusPhase: phase })),
        onDelta: text => patchAssistant(c => ({ ...c, content: c.content + text })),
        onStep: (idx, text) => patchAssistant(c => {
          const next = [...c.steps];
          next[idx] = text;
          return { ...c, steps: next };
        }),
        onImages: images => patchAssistant(c => ({ ...c, images })),
        onSources: sources => patchAssistant(c => ({ ...c, sources })),
        onReset: () => patchAssistant(c => ({ ...c, content: '', steps: [] }))
      });

      this.sessionId.set(done.sessionId);
      patchAssistant(c => ({
        ...c,
        content: done.answer,
        steps: done.steps,
        images: done.images,
        sources: done.sources,
        documents: done.documents,
        inScope: done.inScope,
        reason: done.reason,
        topScore: done.topScore ?? null,
        modelUsed: done.modelUsed,
        analysisMode: done.analysisMode,
        usage: done.usage,
        latencyMs: done.latencyMs,
        streaming: false,
        statusPhase: null
      }));

      const [usage] = await Promise.all([this.api.usageSummary(null, 1), this.status.refresh()]);
      this.quotaModels.set(usage.models);
    } catch (e) {
      patchAssistant(c => ({
        ...c,
        inScope: false,
        reason: 'Error',
        content: e instanceof Error ? e.message : 'Failed to receive response.',
        streaming: false,
        statusPhase: null
      }));
      this.toast.error('Chat error', e);
    } finally {
      this.sending.set(false);
    }
  }

  protected zoom(img: ChatImage): void {
    this.zoomSrc.set(img.url);
    this.zoomCaption.set(`${img.caption} — ${img.documentName} (p. ${img.pageNumber})`);
  }
}
