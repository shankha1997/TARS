import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiError } from '../../../../core/interceptors/http-error.interceptor';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { Project, ProjectApiKey, ProjectUpsert } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { DrawerComponent } from '../../../shared/components/drawer/drawer.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { SnippetViewerComponent } from '../../../shared/components/snippet-viewer/snippet-viewer.component';
import { TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';

type SnippetTab = 'curl' | 'fetch' | 'csharp';

@Component({
  selector: 'app-projects-page',
  imports: [
    ClayArtComponent, ReactiveFormsModule,
    RouterLink,
    DrawerComponent,
    EmptyStateComponent,
    IconComponent,
    SkeletonComponent,
    SnippetViewerComponent,
    TimeAgoPipe
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './projects-page.component.html',
  styleUrl: './projects-page.component.scss'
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
  protected readonly totalDocs = computed(() => this.projects().reduce((sum, p) => sum + p.documentCount, 0));
  protected readonly totalImages = computed(() => this.projects().reduce((sum, p) => sum + p.imageCount, 0));
  protected readonly totalChats = computed(() => this.projects().reduce((sum, p) => sum + p.chatSessionCount, 0));
  protected readonly searchQuery = signal('');
  protected readonly statusFilter = signal<'all' | 'active' | 'inactive'>('all');
  protected readonly filteredProjects = computed(() => {
    const q = this.searchQuery().trim().toLowerCase();
    const status = this.statusFilter();
    return this.projects().filter(p => {
      if (status === 'active' && !p.isActive) return false;
      if (status === 'inactive' && p.isActive) return false;
      if (!q) return true;
      return (
        p.projectName.toLowerCase().includes(q) ||
        p.projectCode.toLowerCase().includes(q) ||
        (p.description ?? '').toLowerCase().includes(q) ||
        (p.defaultModel ?? '').toLowerCase().includes(q) ||
        p.defaultAnalysisMode.toLowerCase().includes(q)
      );
    });
  });
  protected readonly chatModels = computed(() => (this.status.aiSettings()?.availableModels ?? []).filter(m => !m.isEmbedding));

  protected initials(name: string): string {
    const words = name.trim().split(/\s+/).filter(Boolean);
    if (words.length >= 2) return `${words[0][0]}${words[1][0]}`.toUpperCase();
    return (words[0] ?? 'AI').slice(0, 2).toUpperCase();
  }

  protected readonly apiTarget = signal<Project | null>(null);
  protected readonly revealedKey = signal<string | null>(null);
  /** This install cannot decrypt the saved key (it was created by another one), so only a new key can be shown. */
  protected readonly keyUnreadable = signal(false);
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
    usePage({
      section: 'Workspace',
      title: 'Projects & API',
      action: { label: 'New Project', icon: 'plus', run: () => this.openCreate() }
    });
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
        this.keyUnreadable.set(false);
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
    this.keyUnreadable.set(false);
  }

  protected async toggleKeyReveal(p: Project): Promise<void> {
    if (this.revealedKey()) {
      this.revealedKey.set(null);
      return;
    }
    this.loadingKey.set(true);
    try {
      const res: ProjectApiKey = await this.api.projectApiKey(p.projectId);
      this.revealedKey.set(res.apiKey);
    } catch (e) {
      this.keyFailed('Could not reveal API key', e);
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
      this.keyFailed('Could not copy API key', e);
    }
  }

  private keyFailed(title: string, e: unknown): void {
    if (e instanceof ApiError && e.status === 409) this.keyUnreadable.set(true);
    else this.toast.error(title, e);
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
      this.keyUnreadable.set(false);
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
      this.toast.success('pgvector synced', `${res.syncedChunks} chunks (${res.geminiChunks} Gemini + ${res.mockOnlyChunks} mock)`);
    } catch (e) {
      this.toast.error('pgvector sync failed', e);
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
    return {
      curl: 'bash · cURL',
      fetch: 'javascript · browser',
      csharp: 'csharp · HttpClient'
    }[this.snippetTab()];
  }

  protected activeSnippet(): string {
    const p = this.apiTarget();
    if (!p) return '';
    const key = this.revealedKey() ?? '<YOUR_PROJECT_API_KEY>';
    const url = this.api.chatStreamEndpoint(p.projectCode);

    switch (this.snippetTab()) {
      case 'curl':
        return `curl -N -X POST "${url}" \\
  -H "Content-Type: application/json" \\
  -H "X-Project-Api-Key: ${key}" \\
  -d '{"question":"How do I complete the approval workflow?","voice":true}'`;
      case 'fetch':
        return `async function ask(question, onText) {
  const res = await fetch("${url}", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-Project-Api-Key": "${key}"
    },
    body: JSON.stringify({ question, voice: true })
  });
  if (!res.ok) throw new Error((await res.json()).error);

  const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
  let buffer = "", answer = null;
  while (true) {
    const { value, done } = await reader.read();
    if (done) return answer;
    buffer += value;
    const blocks = buffer.split("\\n\\n");
    buffer = blocks.pop();
    for (const block of blocks) {
      const type = block.match(/^event: ?(.*)$/m)?.[1];
      const json = block.match(/^data: ?(.*)$/m)?.[1];
      if (!json) continue;
      const data = JSON.parse(json);
      if (type === "delta") onText(data.text);
      if (type === "done") answer = data; // answer, steps, images, sources
      if (type === "audio")
        new Audio(\`data:\${data.contentType};base64,\${data.audioBase64}\`).play();
      if (type === "error") throw new Error(data.error);
    }
  }
}

// Call it from a click, so the browser allows sound.
ask("Walk me through the steps", text => console.log(text));`;
      case 'csharp':
        return `using var req = new HttpRequestMessage(HttpMethod.Post, "${url}");
req.Headers.Add("X-Project-Api-Key", "${key}");
req.Content = JsonContent.Create(new { question = "What are the documented steps?", voice = true });

using var res = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
res.EnsureSuccessStatusCode();
await using var stream = await res.Content.ReadAsStreamAsync();
await foreach (var e in SseParser.Create(stream).EnumerateAsync()) // System.Net.ServerSentEvents, .NET 9+
{
    using var data = JsonDocument.Parse(e.Data);
    if (e.EventType == "delta")
        Console.Write(data.RootElement.GetProperty("text").GetString());
    if (e.EventType == "audio")
        await File.WriteAllBytesAsync("answer.mp3", data.RootElement.GetProperty("audioBase64").GetBytesFromBase64());
}`;
    }
  }
}
