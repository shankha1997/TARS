import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { Chunk, ModuleDocument, Project, ProjectModule } from '../../core/models';
import { usePage } from '../../core/page.service';
import { routeMatches } from '../../core/route-match';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { DrawerComponent } from '../../shared/drawer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';
import { BrdDropzoneComponent } from './brd-dropzone.component';
import { BrdUploadHistoryComponent } from './brd-upload-history.component';

@Component({
  selector: 'app-modules-page',
  imports: [ReactiveFormsModule, RouterLink, DrawerComponent, EmptyStateComponent, IconComponent, SkeletonComponent, TimeAgoPipe, BrdDropzoneComponent, BrdUploadHistoryComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Modules & BRDs</h1>
        <p>Map HRMS routes to functional modules and index each module's documents (BRD, SOP, PRD). Tickets are matched to a module by route, then triaged against its Top-5 most relevant chunks; the HRMS help chat answers from every module's documents.</p>
      </div>

      @if (loadingProjects()) {
        <div class="card"><app-skeleton [rows]="3" /></div>
      } @else if (projects().length === 0) {
        <div class="card">
          <app-empty-state icon="layers" title="Create a project first"
            description="Modules belong to a project. Register your HRMS in Project Master, then come back to add modules and upload their BRD/PRD documents.">
            <a class="btn btn-primary" routerLink="/projects" [queryParams]="{ new: 1 }"><app-icon name="layers" /> Go to Project Master</a>
          </app-empty-state>
        </div>
      } @else {
        <div class="toolbar card">
          <div class="field" style="min-width:260px">
            <label class="label" for="m-project">Project</label>
            <select id="m-project" class="select" (change)="selectProject(+$any($event.target).value)">
              @for (p of projects(); track p.projectId) { <option [value]="p.projectId" [selected]="p.projectId === selectedId()">{{ p.projectCode }} — {{ p.projectName }}</option> }
            </select>
          </div>
          @if (selected(); as p) {
            <div class="meta">
              <div><span class="xs muted">Base URL</span><div class="mono small truncate">{{ p.baseUrl }}</div></div>
              <div><span class="xs muted">Modules</span><div class="small tnum strong">{{ modules().length }}</div></div>
              <div><span class="xs muted">Indexed</span><div class="small tnum strong">{{ indexedCount() }} / {{ modules().length }}</div></div>
              <div><span class="xs muted">Chunks</span><div class="small tnum strong">{{ totalChunks() }}</div></div>
            </div>
          }
        </div>

        @if (loadingModules()) {
          <div class="card"><app-skeleton [rows]="3" /></div>
        } @else if (modules().length === 0) {
          <div class="card">
            <app-empty-state icon="boxes" title="Add your first module"
              [description]="'Define a functional area of ' + (selected()?.projectName ?? 'this project') + ' with the route pattern its pages use, then drop in its BRD/PRD.'">
              <button class="btn btn-primary" (click)="openCreate()"><app-icon name="plus" /> Add module</button>
            </app-empty-state>
          </div>
        } @else {
          <div class="stack">
            @for (m of modules(); track m.moduleId) {
              <article class="card module fade-in">
                <div class="module-head">
                  <div class="mod-icon" [class.ready]="m.chunkCount > 0"><app-icon [name]="m.chunkCount > 0 ? 'fileText' : 'boxes'" [size]="16" /></div>
                  <div class="grow" style="min-width:0">
                    <div class="row" style="gap:10px;min-width:0"><span class="card-title">{{ m.moduleName }}</span><span class="code-chip route-chip" [title]="m.routePattern">{{ m.routePattern }}</span></div>
                    <div class="small muted row wrap" style="margin-top:4px;gap:6px">
                      @if (m.chunkCount > 0) {
                        <span class="pill success"><span class="dot"></span><span class="tnum">{{ m.chunkCount }}</span>&nbsp;chunks</span>
                        <span class="pill"><span class="tnum">{{ m.documents.length }}</span>&nbsp;{{ m.documents.length === 1 ? 'document' : 'documents' }}</span>
                        @if (m.brdPageCount) { <span class="pill"><span class="tnum">{{ m.brdPageCount }}</span>&nbsp;{{ m.brdPageCount === 1 ? 'page' : 'pages' }}</span> }
                        @if (m.brdOcrPages) { <span class="pill info" title="Scanned or unreadable pages read with Gemini OCR"><span class="dot"></span><span class="tnum">{{ m.brdOcrPages }}</span>&nbsp;OCR</span> }
                        @if (m.uploadedAt) { <span>· updated {{ m.uploadedAt | timeAgo }}</span> }
                      } @else {
                        <span class="pill warning"><span class="dot"></span>No BRD indexed</span><span>Tickets for this module will triage without requirements context.</span>
                      }
                    </div>
                    @if (m.documents.length) {
                      <ul class="doc-list" [attr.aria-label]="'Documents of ' + m.moduleName">
                        @for (d of m.documents; track d.fileName) {
                          <li class="doc-row">
                            <app-icon name="fileText" [size]="13" class="muted" />
                            <span class="doc-name truncate" [title]="d.fileName ?? ''">{{ d.fileName || 'Earlier upload' }}</span>
                            <span class="xs muted tnum doc-meta">{{ d.chunkCount }} chunks@if (d.pageCount) { · {{ d.pageCount }} p.}@if (d.uploadedAt) { · {{ d.uploadedAt | timeAgo }}}</span>
                            @if (!d.hasFile) {
                              <span class="pill" title="The original file was uploaded before TARS kept files, so the help chat can't hand it out. Upload the same file again."><span class="dot"></span>No original</span>
                            }
                            @if (d.embeddingMode === 'mock') {
                              <span class="pill warning" title="Indexed while Gemini was unavailable: retrieval falls back to keyword matching. Upload it again when Gemini is live."><span class="dot"></span>Mock</span>
                            }
                            @if (d.fileName) {
                              <button class="btn btn-ghost btn-icon btn-sm" (click)="removeDocument(m, d)" [disabled]="!!removing()[m.moduleId + '/' + d.fileName]"
                                      [attr.aria-label]="'Remove ' + d.fileName + ' from ' + m.moduleName" [title]="'Remove ' + d.fileName"><app-icon name="x" [size]="14" /></button>
                            }
                          </li>
                        }
                      </ul>
                    }
                  </div>
                  <div class="row" style="gap:4px">
                    @if (m.chunkCount > 0) { <button class="btn btn-secondary btn-sm" (click)="openChunks(m)"><app-icon name="eye" [size]="14" /> View chunks</button> }
                    <button class="btn btn-ghost btn-icon btn-sm" (click)="openEdit(m)" aria-label="Edit module"><app-icon name="pencil" /></button>
                    <button class="btn btn-ghost btn-icon btn-sm" (click)="remove(m)" aria-label="Delete module"><app-icon name="trash" /></button>
                  </div>
                </div>
                <div class="module-drop">
                  <app-brd-dropzone [busy]="!!uploading()[m.moduleId]" [compact]="m.chunkCount > 0" [label]="m.moduleName" (fileSelected)="upload(m, $event)" />
                </div>
              </article>
            }
          </div>
        }
        @if (selectedId(); as projectId) {
          <app-brd-upload-history [projectId]="projectId" [modules]="modules()" [refresh]="uploadsVersion()" />
        }
      }
    </div>

    <!-- Add / edit module -->
    <app-drawer [open]="drawerOpen()" [width]="520" [title]="editing() ? 'Edit module' : 'Add module'"
                [subtitle]="'Project · ' + (selected()?.projectCode ?? '')" (closed)="drawerOpen.set(false)">
      <form [formGroup]="form" (ngSubmit)="save()" id="moduleForm" class="stack lg">
        <div class="field">
          <label class="label" for="mod-name">Module name</label>
          <input id="mod-name" class="input" formControlName="moduleName" placeholder="e.g. Leave Apply" [class.invalid]="bad('moduleName')" />
          @if (bad('moduleName')) { <span class="field-error">Module name is required.</span> }
          <span class="hint">Shown in tickets and emails. The HRMS widget may also send it as a fallback match.</span>
        </div>
        <div class="field">
          <label class="label" for="mod-route">Route pattern</label>
          <input id="mod-route" class="input mono" formControlName="routePattern" placeholder="/hr/leave-apply" [class.invalid]="bad('routePattern')" />
          @if (bad('routePattern')) { <span class="field-error">Route pattern is required.</span> }
          <span class="hint"><span class="mono">*</span> matches one segment, <span class="mono">**</span> any depth, <span class="mono">:id</span> one segment. Child routes match automatically.</span>
        </div>
        <div class="tester">
          <div class="section-label" style="margin-bottom:8px">Test a page URL</div>
          <input class="input mono" [value]="testUrl()" (input)="testUrl.set($any($event.target).value)" placeholder="Paste an HRMS URL or route" aria-label="Test URL" />
          @if (testUrl().trim()) {
            <div class="row small" style="margin-top:8px">
              @if (testResult()) { <span class="pill success"><span class="dot"></span>Matches this module</span> }
              @else { <span class="pill"><span class="dot"></span>No match</span> }
            </div>
          }
        </div>
      </form>
      <ng-container drawer-footer>
        <button type="button" class="btn btn-secondary" (click)="drawerOpen.set(false)">Cancel</button>
        <button type="submit" form="moduleForm" class="btn btn-primary" [disabled]="saving()">
          @if (saving()) { <span class="spinner"></span> } {{ editing() ? 'Save module' : 'Add module' }}
        </button>
      </ng-container>
    </app-drawer>

    <!-- Indexed chunks -->
    <app-drawer [open]="!!chunksFor()" [width]="660" [title]="'Indexed chunks · ' + (chunksFor()?.moduleName ?? '')"
                [subtitle]="loadingChunks() ? 'Loading chunks…' : chunkDocs().length + (chunkDocs().length === 1 ? ' document · ' : ' documents · ') + chunks().length + ' chunks'" (closed)="chunksFor.set(null)">
      <div class="chunk-filters">
        <div class="input-wrap grow">
          <input class="input" [value]="chunkQuery()" (input)="chunkQuery.set($any($event.target).value)" placeholder="Filter chunks by text or section" aria-label="Filter chunks" />
          <span class="input-action muted" style="right:12px"><app-icon name="search" [size]="14" /></span>
        </div>
        @if (chunkDocs().length > 1) {
          <select class="select doc-filter" (change)="chunkDoc.set($any($event.target).value)" aria-label="Filter chunks by document">
            <option value="">All documents</option>
            @for (d of chunkDocs(); track d) { <option [value]="d" [selected]="d === chunkDoc()">{{ d }}</option> }
          </select>
        }
      </div>
      @if (loadingChunks()) { <app-skeleton [rows]="4" /> }
      @else {
        <div class="stack">
          @for (c of filteredChunks(); track c.chunkId) {
            <div class="chunk">
              <div class="row between small" style="margin-bottom:6px">
                <span class="row chunk-title"><span class="code-chip">#{{ c.chunkIndex + 1 }}</span><span class="strong truncate" [title]="c.sectionTitle || ''">{{ c.sectionTitle || 'Untitled section' }}</span>
                  @if (c.documentName && chunkDocs().length > 1) { <span class="xs muted truncate doc-tag" [title]="c.documentName">{{ c.documentName }}</span> }</span>
                <span class="xs muted tnum nowrap">
                  @if (c.startPage) { {{ c.startPage === c.endPage || !c.endPage ? 'p. ' + c.startPage : 'p. ' + c.startPage + '–' + c.endPage }} · }
                  {{ c.wordCount }} words
                </span>
              </div>
              <p class="chunk-text" [class.clamp]="!expanded()[c.chunkId]">{{ c.chunkText }}</p>
              <button class="link-btn xs" (click)="toggleChunk(c.chunkId)">{{ expanded()[c.chunkId] ? 'Show less' : 'Show full chunk' }}</button>
            </div>
          } @empty { <div class="muted small" style="text-align:center;padding:24px">No chunks match “{{ chunkQuery() }}”.</div> }
        </div>
      }
      <ng-container drawer-footer><button class="btn btn-secondary" (click)="chunksFor.set(null)">Close</button></ng-container>
    </app-drawer>
  `,
  styles: [`
    .toolbar { display: flex; align-items: flex-end; gap: 24px; padding: 14px 18px; margin-bottom: 16px; flex-wrap: wrap; }
    .meta { display: flex; gap: 28px; flex-wrap: wrap; min-width: 0; padding-bottom: 4px; }
    .meta > div { min-width: 0; max-width: 320px; }
    .module-head { display: flex; align-items: flex-start; gap: 14px; padding: 16px 18px 12px; }
    .mod-icon { width: 34px; height: 34px; border-radius: 9px; display: grid; place-items: center; background: var(--subtle); border: 1px solid var(--border); color: var(--ink-3); flex: none; }
    .mod-icon.ready { background: var(--success-bg); border-color: var(--success-border); color: var(--success); }
    .module-drop { padding: 0 18px 16px 66px; }
    .tester { padding: 14px; border-radius: var(--r-md); background: var(--surface-hover); border: 1px solid var(--border); }
    .route-chip { min-width: 0; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .doc-list { list-style: none; margin: 10px 0 0; padding: 0; display: flex; flex-direction: column; gap: 4px; }
    .doc-row { display: flex; align-items: center; gap: 8px; min-width: 0; padding: 4px 4px 4px 10px; border-radius: var(--r-sm); background: var(--surface-hover); border: 1px solid var(--border); }
    .doc-name { min-width: 0; flex: 1 1 auto; font-size: 13px; color: var(--ink-2); }
    .doc-meta { white-space: nowrap; flex: none; }
    .chunk-filters { display: flex; gap: 10px; margin-bottom: 14px; flex-wrap: wrap; }
    .chunk-filters .input-wrap { min-width: 200px; }
    .doc-filter { width: auto; max-width: 260px; }
    .chunk-title { gap: 8px; min-width: 0; }
    .doc-tag { max-width: 200px; }
    .chunk { border: 1px solid var(--border); border-radius: var(--r-md); padding: 12px 14px; }
    .chunk-text { white-space: pre-wrap; font-size: 13px; color: var(--ink-2); line-height: 1.6; margin-bottom: 4px; }
    .chunk-text.clamp { display: -webkit-box; -webkit-line-clamp: 5; -webkit-box-orient: vertical; overflow: hidden; }
    @media (max-width: 720px) { .module-drop { padding-left: 18px; } .module-head { flex-wrap: wrap; } .doc-meta { display: none; } .doc-filter { max-width: none; width: 100%; } .doc-tag { display: none; } }
  `]
})
export class ModulesPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly status = inject(SetupStatusService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);

  protected readonly projects = signal<Project[]>([]);
  protected readonly selectedId = signal<number | null>(null);
  protected readonly selected = computed(() => this.projects().find(p => p.projectId === this.selectedId()) ?? null);
  protected readonly modules = signal<ProjectModule[]>([]);
  protected readonly loadingProjects = signal(true);
  protected readonly loadingModules = signal(false);
  protected readonly uploading = signal<Record<number, boolean>>({});
  /** Bumped after uploads and deletes so the Upload history card reloads. */
  protected readonly uploadsVersion = signal(0);
  protected readonly indexedCount = computed(() => this.modules().filter(m => m.chunkCount > 0).length);
  protected readonly totalChunks = computed(() => this.modules().reduce((n, m) => n + m.chunkCount, 0));

  protected readonly drawerOpen = signal(false);
  protected readonly editing = signal<ProjectModule | null>(null);
  protected readonly saving = signal(false);
  protected readonly submitted = signal(false);
  protected readonly testUrl = signal('');
  private readonly routePattern = signal('');
  protected readonly testResult = computed(() => !!this.routePattern().trim() && routeMatches(this.routePattern(), this.testUrl()));
  protected readonly form = this.fb.nonNullable.group({
    moduleName: ['', [Validators.required, Validators.maxLength(200)]],
    routePattern: ['', [Validators.required, Validators.maxLength(300)]]
  });

  protected readonly chunksFor = signal<ProjectModule | null>(null);
  protected readonly chunks = signal<Chunk[]>([]);
  protected readonly loadingChunks = signal(false);
  protected readonly chunkQuery = signal('');
  /** Document filter in the chunk drawer ('' = all). */
  protected readonly chunkDoc = signal('');
  protected readonly chunkDocs = computed(() => [...new Set(this.chunks().map(c => c.documentName).filter((d): d is string => !!d))]);
  protected readonly expanded = signal<Record<number, boolean>>({});
  protected readonly filteredChunks = computed(() => {
    const q = this.chunkQuery().trim().toLowerCase();
    const doc = this.chunkDoc();
    return this.chunks().filter(c => (!doc || c.documentName === doc) &&
      (!q || c.chunkText.toLowerCase().includes(q) || (c.sectionTitle ?? '').toLowerCase().includes(q)));
  });
  /** Documents being removed, keyed "moduleId/fileName". */
  protected readonly removing = signal<Record<string, boolean>>({});

  private readonly page = usePage({ section: 'Setup', title: 'Modules & BRDs', action: { label: 'Add module', icon: 'plus', run: () => this.openCreate(), disabled: true } });

  constructor() {
    this.form.controls.routePattern.valueChanges.subscribe(v => this.routePattern.set(v));
    void this.loadProjects();
  }

  private async loadProjects(): Promise<void> {
    try {
      const projects = await this.api.projects();
      this.projects.set(projects);
      const fromUrl = Number(this.route.snapshot.queryParamMap.get('project'));
      const initial = projects.find(p => p.projectId === fromUrl) ?? projects[0];
      if (initial) await this.selectProject(initial.projectId, false);
    } catch (e) {
      this.toast.error('Could not load projects', e);
    } finally {
      this.loadingProjects.set(false);
    }
  }

  protected async selectProject(id: number, updateUrl = true): Promise<void> {
    this.selectedId.set(id);
    this.page.setAction({ label: 'Add module', icon: 'plus', run: () => this.openCreate(), disabled: false });
    if (updateUrl) void this.router.navigate([], { queryParams: { project: id }, replaceUrl: true });
    await this.loadModules(true);
  }

  private async loadModules(showSkeleton = false): Promise<void> {
    const id = this.selectedId();
    if (!id) return;
    if (showSkeleton) this.loadingModules.set(true);
    try {
      this.modules.set(await this.api.modules(id));
    } catch (e) {
      this.toast.error('Could not load modules', e);
    } finally {
      this.loadingModules.set(false);
    }
  }

  protected bad(name: 'moduleName' | 'routePattern'): boolean {
    const c = this.form.controls[name];
    return c.invalid && (c.touched || this.submitted());
  }

  protected openCreate(): void {
    if (!this.selectedId()) return;
    this.editing.set(null);
    this.submitted.set(false);
    this.testUrl.set('');
    this.form.reset({ moduleName: '', routePattern: '' });
    this.drawerOpen.set(true);
  }

  protected openEdit(m: ProjectModule): void {
    this.editing.set(m);
    this.submitted.set(false);
    this.testUrl.set('');
    this.form.reset({ moduleName: m.moduleName, routePattern: m.routePattern });
    this.drawerOpen.set(true);
  }

  protected async save(): Promise<void> {
    this.submitted.set(true);
    this.form.markAllAsTouched();
    const projectId = this.selectedId();
    if (this.form.invalid || !projectId) return;
    const v = this.form.getRawValue();
    const body = { moduleName: v.moduleName.trim(), routePattern: v.routePattern.trim() };
    this.saving.set(true);
    try {
      const editing = this.editing();
      if (editing) {
        await this.api.updateModule(projectId, editing.moduleId, body);
        this.toast.success('Module saved', body.moduleName);
      } else {
        await this.api.createModule(projectId, body);
        this.toast.success('Module added', 'Drop its BRD/PRD to enable requirement-aware triage.');
      }
      this.drawerOpen.set(false);
      await Promise.all([this.loadModules(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not save module', e);
    } finally {
      this.saving.set(false);
    }
  }

  protected async upload(m: ProjectModule, file: File): Promise<void> {
    this.uploading.update(u => ({ ...u, [m.moduleId]: true }));
    try {
      const r = await this.api.uploadBrd(m.moduleId, file);
      const pages = `${r.pageCount} ${r.pageCount === 1 ? 'page' : 'pages'}` + (r.ocrPages ? ` · ${r.ocrPages} OCR` : '');
      this.toast.success(`${r.chunkCount} chunks indexed`,
        `${r.fileName} · ${pages} · ${r.embeddingMode === 'gemini' ? 'Gemini embeddings' : 'local mock embeddings'}`);
      if (r.warnings?.length) this.toast.info(`${r.skippedPages || r.warnings.length} page(s) need attention`, r.warnings.join(' '));
      await Promise.all([this.loadModules(), this.status.refresh()]);
    } catch (e) {
      this.toast.error(`Upload failed for ${file.name}`, e);
    } finally {
      this.uploading.update(u => ({ ...u, [m.moduleId]: false }));
      this.uploadsVersion.update(v => v + 1);   // failed uploads are logged too
    }
  }

  protected async openChunks(m: ProjectModule): Promise<void> {
    this.chunksFor.set(m);
    this.chunkQuery.set('');
    this.chunkDoc.set('');
    this.expanded.set({});
    this.loadingChunks.set(true);
    try {
      this.chunks.set(await this.api.chunks(m.moduleId));
    } catch (e) {
      this.toast.error('Could not load chunks', e);
    } finally {
      this.loadingChunks.set(false);
    }
  }

  protected toggleChunk(id: number): void { this.expanded.update(x => ({ ...x, [id]: !x[id] })); }

  /** Removes one document (its chunks) from a module; the module and its other documents stay. */
  protected async removeDocument(m: ProjectModule, d: ModuleDocument): Promise<void> {
    if (!d.fileName) return;
    const others = m.documents.length - 1;
    const ok = await this.confirm.ask({
      title: `Remove ${d.fileName}?`,
      message: `Its ${d.chunkCount} chunk(s) are deleted from ${m.moduleName}. ` +
        (others > 0 ? `The module keeps its other ${others === 1 ? 'document' : `${others} documents`}.` : 'The module will have no document; the help chat and triage lose its requirements.') +
        ' Upload the file again to bring it back.',
      confirmLabel: 'Remove document', danger: true
    });
    if (!ok) return;
    const key = `${m.moduleId}/${d.fileName}`;
    this.removing.update(r => ({ ...r, [key]: true }));
    try {
      await this.api.removeDocument(m.moduleId, d.fileName);
      this.toast.success('Document removed', `${d.fileName} · ${m.moduleName}`);
      await Promise.all([this.loadModules(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
    } catch (e) {
      this.toast.error('Could not remove the document', e);
    } finally {
      this.removing.update(r => ({ ...r, [key]: false }));
    }
  }

  protected async remove(m: ProjectModule): Promise<void> {
    const projectId = this.selectedId();
    if (!projectId) return;
    const ok = await this.confirm.ask({
      title: `Delete ${m.moduleName}?`,
      message: `This removes the module and its ${m.chunkCount} indexed chunk(s). Existing tickets keep their module name.`,
      confirmLabel: 'Delete module', danger: true
    });
    if (!ok) return;
    try {
      await this.api.deleteModule(projectId, m.moduleId);
      this.toast.success('Module deleted', m.moduleName);
      await Promise.all([this.loadModules(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
    } catch (e) {
      this.toast.error('Could not delete module', e);
    }
  }
}
