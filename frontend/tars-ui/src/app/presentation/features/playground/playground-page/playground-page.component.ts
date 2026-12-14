import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  inject,
  signal,
  viewChild
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import {
  AnalysisMode,
  ChatDocument,
  ChatImage,
  ChatSessionSummary,
  ChatSource,
  ChatUsage,
  IconName,
  ModelQuotaStatus,
  Project,
  ProjectDocument
} from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ChatMessageCardComponent } from '../../../shared/components/chat-message-card/chat-message-card.component';
import { DrawerComponent } from '../../../shared/components/drawer/drawer.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { LightboxComponent } from '../../../shared/components/lightbox/lightbox.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';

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

interface StarterPrompt {
  icon: IconName;
  title: string;
  prompt: string;
  description: string;
}

const MODE_PRESETS: { mode: AnalysisMode; label: string; model: string; hint: string }[] = [
  { mode: 'Fast', label: 'Fast', model: 'gemini-3.5-flash-lite', hint: 'Quick lookup · Gemini 3.5 Flash-Lite' },
  { mode: 'Balanced', label: 'Balanced', model: 'gemini-3.8-flash', hint: 'Default depth · Gemini 3.8 Flash' },
  { mode: 'Deep', label: 'Deep', model: 'gemini-4-hydrogen', hint: 'Multi-doc synthesis · Gemini 4 Hydrogen' },
  { mode: 'StrictVisual', label: 'Precision', model: 'gemini-4-neon', hint: 'Max visuals & strictness · Gemini 4 Neon' }
];

const STARTER_PROMPTS: StarterPrompt[] = [
  {
    icon: 'zap',
    title: 'Step-by-Step Repro Guide',
    prompt: 'What are the main steps in this workflow?',
    description: 'Walk through exact screens, fields, and actions'
  },
  {
    icon: 'layers',
    title: 'Approvals & Role Matrix',
    prompt: 'What approval stages and rules apply?',
    description: 'See initiators, approvers, and status transitions'
  },
  {
    icon: 'sliders',
    title: 'Validations & Edge Cases',
    prompt: 'What preconditions, mandatory fields, and rules are documented?',
    description: 'Inspect documented constraints and exceptions'
  },
  {
    icon: 'shield',
    title: 'Test Out-of-Scope Gate',
    prompt: 'Write a Python script to scrape the internet',
    description: 'Verify zero-hallucination guardrail enforcement'
  }
];

@Component({
  selector: 'app-playground-page',
  imports: [
    FormsModule,
    RouterLink,
    ChatMessageCardComponent,
    DrawerComponent,
    EmptyStateComponent,
    IconComponent,
    LightboxComponent,
    SkeletonComponent,
    TimeAgoPipe
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './playground-page.component.html',
  styleUrl: './playground-page.component.scss'
})
export class PlaygroundPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  protected readonly status = inject(SetupStatusService);

  private readonly composerRef = viewChild<ElementRef<HTMLTextAreaElement>>('composerInput');
  private streamAbort: AbortController | null = null;

  protected readonly presets = MODE_PRESETS;
  protected readonly starters = STARTER_PROMPTS;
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
  protected readonly sessionsOpen = signal(false);
  protected readonly loadingSessions = signal(false);
  protected readonly projectSessions = signal<ChatSessionSummary[]>([]);
  protected draft = '';

  protected readonly activeProject = computed(
    () => this.projects().find(p => p.projectCode === this.selectedCode()) ?? null
  );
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
    try {
      this.documents.set(await this.api.documents(p.projectId));
    } catch {
      this.documents.set([]);
    }
  }

  protected async openSessionsDrawer(): Promise<void> {
    this.sessionsOpen.set(true);
    const project = this.activeProject();
    if (!project) return;
    this.loadingSessions.set(true);
    try {
      const page = await this.api.chatHistory({ projectId: project.projectId, page: 1, pageSize: 20 });
      this.projectSessions.set(page.items);
    } catch (e) {
      this.toast.error('Could not load project conversations', e);
    } finally {
      this.loadingSessions.set(false);
    }
  }

  protected async pickSession(sessionId: string): Promise<void> {
    this.sessionsOpen.set(false);
    await this.loadExistingSession(sessionId);
    this.scrollToBottom(true);
  }

  private async loadExistingSession(sessionId: string): Promise<void> {
    try {
      const detail = await this.api.chatSession(sessionId);
      this.sessionId.set(detail.session.sessionId);
      if (detail.session.modelUsed && detail.session.modelUsed !== 'mock') {
        this.selectedModel.set(detail.session.modelUsed);
      }
      this.messages.set(
        detail.messages.map(m => ({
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
        }))
      );
    } catch (e) {
      this.toast.error('Could not load chat session', e);
    }
  }

  protected pickPreset(preset: (typeof MODE_PRESETS)[number]): void {
    this.analysisMode.set(preset.mode);
    this.selectedModel.set(preset.model);
  }

  protected newChat(): void {
    this.streamAbort?.abort();
    this.streamAbort = null;
    this.sending.set(false);
    this.sessionId.set(null);
    this.messages.set([]);
    queueMicrotask(() => this.composerRef()?.nativeElement.focus());
  }

  protected usePrompt(text: string): void {
    this.draft = text;
    void this.send();
  }

  protected stopStreaming(): void {
    this.streamAbort?.abort();
  }

  protected resizeInput(): void {
    const el = this.composerRef()?.nativeElement;
    if (!el) return;
    el.style.height = 'auto';
    el.style.height = `${Math.min(el.scrollHeight, 180)}px`;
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
    const ta = this.composerRef()?.nativeElement;
    if (ta) ta.style.height = 'auto';

    this.sending.set(true);
    const abortCtrl = new AbortController();
    this.streamAbort = abortCtrl;
    const userId = `u-${Date.now()}`;
    const assistantId = `a-${Date.now()}`;

    this.messages.update(list => [
      ...list,
      {
        id: userId,
        role: 'user',
        content: q,
        steps: [],
        images: [],
        sources: [],
        documents: [],
        inScope: null,
        reason: null,
        topScore: null,
        modelUsed: null,
        analysisMode: null,
        usage: null,
        latencyMs: null,
        streaming: false,
        statusPhase: null,
        createdAt: new Date().toISOString()
      },
      {
        id: assistantId,
        role: 'assistant',
        content: '',
        steps: [],
        images: [],
        sources: [],
        documents: [],
        inScope: null,
        reason: null,
        topScore: null,
        modelUsed: this.selectedModel(),
        analysisMode: this.analysisMode(),
        usage: null,
        latencyMs: null,
        streaming: true,
        statusPhase: 'searching',
        createdAt: new Date().toISOString()
      }
    ]);
    this.scrollToBottom(true);

    const patchAssistant = (fn: (cur: LiveChatItem) => LiveChatItem) =>
      this.messages.update(list => list.map(item => (item.id === assistantId ? fn(item) : item)));

    try {
      const done = await this.api.chatStream(
        code,
        {
          question: q,
          sessionId: this.sessionId(),
          documentName: this.selectedDocName(),
          modelOverride: this.selectedModel(),
          analysisMode: this.analysisMode(),
          includeImages: this.includeImages()
        },
        {
          onStatus: phase => patchAssistant(c => ({ ...c, statusPhase: phase })),
          onDelta: text => {
            patchAssistant(c => ({ ...c, content: c.content + text }));
            this.scrollToBottom(false);
          },
          onStep: (idx, text) => {
            patchAssistant(c => {
              const next = [...c.steps];
              next[idx] = text;
              return { ...c, steps: next };
            });
            this.scrollToBottom(false);
          },
          onImages: images => patchAssistant(c => ({ ...c, images })),
          onSources: sources => patchAssistant(c => ({ ...c, sources })),
          onReset: () => patchAssistant(c => ({ ...c, content: '', steps: [] }))
        },
        abortCtrl.signal
      );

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
      this.scrollToBottom(false);

      const [usage] = await Promise.all([this.api.usageSummary(null, 1), this.status.refresh()]);
      this.quotaModels.set(usage.models);
    } catch (e) {
      if (abortCtrl.signal.aborted) {
        patchAssistant(c => ({
          ...c,
          content: c.content || 'Generation stopped.',
          inScope: c.content || c.steps.length > 0 ? c.inScope : null,
          reason: c.content || c.steps.length > 0 ? c.reason : 'Stopped',
          streaming: false,
          statusPhase: null
        }));
      } else {
        patchAssistant(c => ({
          ...c,
          inScope: false,
          reason: 'Error',
          content: e instanceof Error ? e.message : 'Failed to receive response.',
          streaming: false,
          statusPhase: null
        }));
        this.toast.error('Chat error', e);
      }
    } finally {
      if (this.streamAbort === abortCtrl) this.streamAbort = null;
      this.sending.set(false);
    }
  }

  protected scrollToBottom(force: boolean): void {
    const scroller = this.hostRef.nativeElement.closest('.content');
    if (!scroller) return;
    requestAnimationFrame(() => {
      const distance = scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight;
      if (force || distance < 220) {
        scroller.scrollTo({ top: scroller.scrollHeight, behavior: force ? 'smooth' : 'auto' });
      }
    });
  }

  protected zoom(img: ChatImage): void {
    this.zoomSrc.set(img.url);
    this.zoomCaption.set(`${img.caption} — ${img.documentName} (p. ${img.pageNumber})`);
  }
}
