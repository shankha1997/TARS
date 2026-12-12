import { ChangeDetectionStrategy, Component, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { BatchUploadError, Chunk, ModuleImage, Project, ProjectDocument } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { DrawerComponent } from '../../shared/drawer.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { LightboxComponent } from '../../shared/lightbox.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { TimeAgoPipe } from '../../shared/time-ago.pipe';
import { BrdDropzoneComponent } from './brd-dropzone.component';
import { BrdUploadHistoryComponent } from './brd-upload-history.component';

@Component({
  selector: 'app-knowledge-page',
  imports: [RouterLink, DrawerComponent, EmptyStateComponent, IconComponent, LightboxComponent, SkeletonComponent, TimeAgoPipe, BrdDropzoneComponent, BrdUploadHistoryComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Knowledge Base</h1>
        <p>Upload SOPs, BRDs, PRDs, and manuals directly to a project. TARS automatically chunks sections, runs OCR on scanned pages, and extracts diagrams/screenshots for grounded visual answers.</p>
      </div>

      @if (loadingProjects()) {
        <div class="card"><app-skeleton [rows]="3" /></div>
      } @else if (projects().length === 0) {
        <div class="card">
          <app-empty-state icon="layers" title="Create a project first"
            description="Uploaded documents belong to a project. Create a chatbot project first, then upload SOPs, BRDs, and guides here.">
            <a class="btn btn-primary" routerLink="/projects" [queryParams]="{ new: 1 }"><app-icon name="layers" /> Go to Projects &amp; APIs</a>
          </app-empty-state>
        </div>
      } @else {
        <div class="toolbar card">
          <div class="field" style="min-width:250px">
            <label class="label" for="kb-project">Project</label>
            <select id="kb-project" class="select" (change)="selectProject(+$any($event.target).value)">
              @for (p of projects(); track p.projectId) {
                <option [value]="p.projectId" [selected]="p.projectId === selectedId()">{{ p.projectCode }} — {{ p.projectName }}</option>
              }
            </select>
          </div>
          @if (selected(); as p) {
            <div class="kb-meta grow">
              <div><span class="xs muted">Documents</span><div class="small tnum strong">{{ documents().length }}</div></div>
              <div><span class="xs muted">Chunks</span><div class="small tnum strong">{{ totalChunks() }}</div></div>
              <div><span class="xs muted">Visuals</span><div class="small tnum strong">{{ totalImages() }}</div></div>
              <div><span class="xs muted">Strictness</span><div class="small tnum strong">{{ p.strictnessThreshold.toFixed(2) }}</div></div>
            </div>
            <div class="toolbar-actions">
              <button type="button" class="btn btn-secondary btn-sm" (click)="syncVectors()" [disabled]="syncingVectors()">
                @if (syncingVectors()) { <span class="spinner"></span> } @else { <app-icon name="database" [size]="13" /> }
                Sync Qdrant Vectors
              </button>
              <button type="button" class="btn btn-secondary btn-sm" (click)="reindexProject()" [disabled]="reindexing() || documents().length === 0">
                @if (reindexing()) { <span class="spinner"></span> } @else { <app-icon name="refresh" [size]="13" /> }
                Re-Index All
              </button>
              <a class="btn btn-tonal btn-sm" [routerLink]="['/playground', p.projectCode]">
                <app-icon name="messageSquare" [size]="13" /> Open Playground
              </a>
            </div>
          }
        </div>

        <!-- Direct Project Upload Dropzone (up to 50 files per batch) -->
        <section class="card upload-card fade-in">
          <app-brd-dropzone #dropzone [busy]="uploading()" [compact]="documents().length > 0"
                            [progress]="uploadProgress()"
                            [label]="selected()?.projectName ?? 'project'"
                            (filesSelected)="uploadFiles($event)" />
          @if (batchErrors().length > 0) {
            <div class="callout warning" style="margin-top:12px">
              <app-icon name="alert" class="callout-icon" />
              <div class="grow">
                <div class="row between">
                  <h4>{{ batchErrors().length }} file(s) failed in batch</h4>
                  <button type="button" class="btn btn-ghost btn-sm" (click)="batchErrors.set([])">Dismiss</button>
                </div>
                <ul class="batch-err-list">
                  @for (err of batchErrors(); track err.fileName) {
                    <li class="xs"><span class="mono strong">{{ err.fileName }}</span>: {{ err.error }}</li>
                  }
                </ul>
              </div>
            </div>
          }
        </section>

        @if (loadingDocs()) {
          <div class="card"><app-skeleton [rows]="3" /></div>
        } @else {
          <section class="card docs-card fade-in">
            <div class="card-header">
              <div>
                <div class="card-title">Indexed Documents</div>
                <div class="card-subtitle tnum">
                  {{ documents().length }} {{ documents().length === 1 ? 'document' : 'documents' }} · {{ totalChunks() }} chunks · {{ totalImages() }} visuals
                </div>
              </div>
              @if (totalChunks() > 0) {
                <button type="button" class="btn btn-secondary btn-sm" (click)="openInspector()">
                  <app-icon name="eye" [size]="14" /> Inspect Chunks &amp; Visuals
                </button>
              }
            </div>

            @if (documents().length === 0) {
              <app-empty-state icon="fileText" title="No documents indexed yet"
                [description]="'Drop your SOP, BRD, PRD, or guide files in the dropzone above to index knowledge directly into ' + (selected()?.projectName ?? 'this project') + '.'" />
            } @else {
              <ul class="doc-list" aria-label="Uploaded project documents">
                @for (d of documents(); track d.fileName) {
                  <li class="doc-row">
                    <div class="doc-icon"><app-icon name="fileText" [size]="16" /></div>
                    <div class="grow" style="min-width:0">
                      <div class="doc-head">
                        <span class="doc-name truncate" [title]="d.fileName ?? ''">{{ d.fileName || 'Uploaded document' }}</span>
                        @if (d.embeddingMode === 'gemini') {
                          <span class="pill success"><span class="dot"></span>Gemini</span>
                        } @else if (d.embeddingMode === 'mock') {
                          <span class="pill warning"><span class="dot"></span>Mock</span>
                        }
                      </div>
                      <div class="doc-stats xs muted tnum">
                        <span>{{ d.chunkCount }} chunks</span>
                        @if (d.pageCount) { <span>· {{ d.pageCount }} p.</span> }
                        @if (d.ocrPages) { <span>· {{ d.ocrPages }} OCR</span> }
                        <span class="pill indigo" title="Extracted diagrams &amp; screenshots">
                          <app-icon name="image" [size]="10" />&nbsp;{{ d.imageCount }} {{ d.imageCount === 1 ? 'visual' : 'visuals' }}
                        </span>
                        @if (d.uploadedAt) { <span>· updated {{ d.uploadedAt | timeAgo }}</span> }
                      </div>
                    </div>
                    <div class="doc-actions">
                      @if (d.fileName) {
                        <button type="button" class="btn btn-secondary btn-sm" (click)="openInspector(d.fileName)">
                          <app-icon name="eye" [size]="13" /> Inspect
                        </button>
                        <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="reindexDoc(d.fileName)"
                                [disabled]="reindexing()" title="Re-index document" [attr.aria-label]="'Re-index ' + d.fileName">
                          <app-icon name="refresh" [size]="14" />
                        </button>
                        <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="removeDocument(d)"
                                [disabled]="!!removing()[d.fileName]" title="Delete document" [attr.aria-label]="'Remove ' + d.fileName">
                          <app-icon name="trash" [size]="14" />
                        </button>
                      }
                    </div>
                  </li>
                }
              </ul>
            }
          </section>
        }

        @if (selectedId(); as projectId) {
          <app-brd-upload-history [projectId]="projectId" [refresh]="uploadsVersion()" />
        }
      }
    </div>

    <!-- Chunk & Visual Inspector Drawer -->
    <app-drawer [open]="inspectorOpen()" [width]="720"
                [title]="'Chunk & Visual Inspector · ' + (selected()?.projectName ?? '')"
                [subtitle]="loadingInspector() ? 'Loading…' : filteredChunks().length + ' chunks · ' + filteredImages().length + ' extracted figures'"
                (closed)="inspectorOpen.set(false)">
      <div class="inspector-bar">
        <div class="tabs">
          <button type="button" class="tab" [class.active]="inspectorTab() === 'chunks'" (click)="inspectorTab.set('chunks')">
            Text Chunks ({{ filteredChunks().length }})
          </button>
          <button type="button" class="tab" [class.active]="inspectorTab() === 'visuals'" (click)="inspectorTab.set('visuals')">
            Extracted Visuals ({{ filteredImages().length }})
          </button>
        </div>
        @if (chunkDocs().length > 1) {
          <select class="select doc-filter" (change)="chunkDoc.set($any($event.target).value)" aria-label="Filter by document">
            <option value="">All documents</option>
            @for (d of chunkDocs(); track d) { <option [value]="d" [selected]="d === chunkDoc()">{{ d }}</option> }
          </select>
        }
      </div>

      @if (loadingInspector()) {
        <app-skeleton [rows]="4" />
      } @else if (inspectorTab() === 'chunks') {
        <div class="input-wrap" style="margin-bottom:12px">
          <input class="input" [value]="chunkQuery()" (input)="chunkQuery.set($any($event.target).value)" placeholder="Filter chunks by text or section…" aria-label="Filter chunks" />
          <span class="input-action muted" style="right:12px"><app-icon name="search" [size]="14" /></span>
        </div>
        <div class="chunk-list">
          @for (c of filteredChunks(); track c.chunkId) {
            <div class="chunk-card">
              <div class="row between small" style="margin-bottom:6px">
                <span class="row" style="gap:8px;min-width:0">
                  <span class="code-chip">#{{ c.chunkIndex + 1 }}</span>
                  <span class="strong truncate" [title]="c.sectionTitle || ''">{{ c.sectionTitle || 'Untitled section' }}</span>
                  @if (c.documentName) { <span class="xs muted truncate">{{ c.documentName }}</span> }
                </span>
                <span class="xs muted tnum nowrap">
                  @if (c.imageCount > 0) { <span class="pill indigo">{{ c.imageCount }} fig</span>&nbsp; }
                  @if (c.startPage) { {{ c.startPage === c.endPage || !c.endPage ? 'p. ' + c.startPage : 'p. ' + c.startPage + '–' + c.endPage }} · }
                  {{ c.wordCount }}w
                </span>
              </div>
              <p class="chunk-text" [class.clamp]="!expanded()[c.chunkId]">{{ c.chunkText }}</p>
              <button type="button" class="link-btn xs" (click)="toggleChunk(c.chunkId)">{{ expanded()[c.chunkId] ? 'Show less' : 'Show full chunk' }}</button>
            </div>
          } @empty {
            <div class="muted small" style="text-align:center;padding:24px">No matching chunks found.</div>
          }
        </div>
      } @else {
        @if (filteredImages().length === 0) {
          <app-empty-state icon="image" title="No extracted visual figures"
            description="Upload a PDF or DOCX containing screenshots, flowcharts, or architecture diagrams to see them extracted here." />
        } @else {
          <div class="visual-grid">
            @for (img of filteredImages(); track img.imageId) {
              <button type="button" class="visual-card" (click)="zoom(img.url, (img.caption || img.documentName) + ' · p. ' + img.pageNumber)">
                <img [src]="img.url" [alt]="img.caption || img.documentName" loading="lazy" />
                <div class="visual-meta">
                  <div class="xs strong truncate">{{ img.caption || ('Figure ' + img.figureOrder) }}</div>
                  <div class="xs muted truncate">{{ img.documentName }} · p. {{ img.pageNumber }} ({{ img.width }}×{{ img.height }})</div>
                </div>
              </button>
            }
          </div>
        }
      }
      <ng-container drawer-footer>
        <button type="button" class="btn btn-secondary" (click)="reindexProject()" [disabled]="reindexing()">Re-Index Documents</button>
        <button type="button" class="btn btn-secondary" (click)="inspectorOpen.set(false)">Close</button>
      </ng-container>
    </app-drawer>

    <app-lightbox [src]="zoomSrc()" [caption]="zoomCaption()" (closed)="zoomSrc.set(null)" />
  `,
  styles: [`
    .toolbar { display: flex; align-items: flex-end; gap: 20px; padding: 14px 18px; margin-bottom: 16px; flex-wrap: wrap; }
    .kb-meta { display: flex; gap: 24px; flex-wrap: wrap; padding-bottom: 4px; }
    .toolbar-actions { display: flex; gap: 8px; flex-wrap: wrap; }
    .upload-card { padding: 14px; margin-bottom: 16px; }
    .batch-err-list { margin: 6px 0 0 16px; padding: 0; display: flex; flex-direction: column; gap: 3px; }
    .docs-card { margin-bottom: 4px; }
    .doc-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; }
    .doc-row { display: flex; align-items: center; gap: 14px; padding: 13px 18px; border-top: 1px solid var(--border); min-width: 0; }
    .doc-row:first-child { border-top: 0; }
    .doc-icon { width: 34px; height: 34px; border-radius: 9px; display: grid; place-items: center; background: var(--success-bg); border: 1px solid var(--success-border); color: var(--success); flex: none; }
    .doc-head { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; min-width: 0; }
    .doc-name { font-size: 13.5px; font-weight: 600; color: var(--ink); max-width: 100%; }
    .doc-stats { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; margin-top: 4px; }
    .doc-actions { display: flex; align-items: center; gap: 4px; flex: none; }
    .inspector-bar { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; margin-bottom: 14px; }
    .doc-filter { width: auto; max-width: 240px; }
    .chunk-list { display: flex; flex-direction: column; gap: 10px; }
    .chunk-card { border: 1px solid var(--border); border-radius: var(--r-md); padding: 12px 14px; background: var(--subtle); }
    .chunk-text { white-space: pre-wrap; font-size: 13px; color: var(--ink-2); line-height: 1.6; margin-bottom: 4px; }
    .chunk-text.clamp { display: -webkit-box; -webkit-line-clamp: 5; -webkit-box-orient: vertical; overflow: hidden; }
    .visual-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 280px), 1fr)); gap: 12px; }
    @media (max-width: 720px) { .doc-row { flex-wrap: wrap; } .doc-actions { width: 100%; justify-content: flex-end; } }
  `]
})
export class KnowledgePageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly status = inject(SetupStatusService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly projects = signal<Project[]>([]);
  protected readonly selectedId = signal<number | null>(null);
  protected readonly selected = computed(() => this.projects().find(p => p.projectId === this.selectedId()) ?? null);
  protected readonly documents = signal<ProjectDocument[]>([]);
  protected readonly loadingProjects = signal(true);
  protected readonly loadingDocs = signal(false);
  protected readonly uploading = signal(false);
  protected readonly uploadProgress = signal<number | null>(null);
  protected readonly batchErrors = signal<BatchUploadError[]>([]);
  protected readonly removing = signal<Record<string, boolean>>({});
  protected readonly syncingVectors = signal(false);
  protected readonly reindexing = signal(false);
  protected readonly uploadsVersion = signal(0);
  private readonly dropzone = viewChild<BrdDropzoneComponent>('dropzone');

  protected readonly totalChunks = computed(() => this.documents().reduce((n, d) => n + d.chunkCount, 0));
  protected readonly totalImages = computed(() => this.documents().reduce((n, d) => n + d.imageCount, 0));

  protected readonly inspectorOpen = signal(false);
  protected readonly inspectorTab = signal<'chunks' | 'visuals'>('chunks');
  protected readonly loadingInspector = signal(false);
  protected readonly chunks = signal<Chunk[]>([]);
  protected readonly images = signal<ModuleImage[]>([]);
  protected readonly chunkQuery = signal('');
  protected readonly chunkDoc = signal('');
  protected readonly expanded = signal<Record<number, boolean>>({});
  protected readonly zoomSrc = signal<string | null>(null);
  protected readonly zoomCaption = signal('');

  protected readonly chunkDocs = computed(() => [...new Set(this.chunks().map(c => c.documentName).filter((d): d is string => !!d))]);
  protected readonly filteredChunks = computed(() => {
    const q = this.chunkQuery().trim().toLowerCase();
    const doc = this.chunkDoc();
    return this.chunks().filter(c => (!doc || c.documentName === doc) &&
      (!q || c.chunkText.toLowerCase().includes(q) || (c.sectionTitle ?? '').toLowerCase().includes(q)));
  });
  protected readonly filteredImages = computed(() => {
    const doc = this.chunkDoc();
    return this.images().filter(i => !doc || i.documentName === doc);
  });

  constructor() {
    usePage({ section: 'Workspace', title: 'Knowledge Base' });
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
    this.batchErrors.set([]);
    this.dropzone()?.clearQueue();
    if (updateUrl) void this.router.navigate([], { queryParams: { project: id }, replaceUrl: true });
    await this.loadDocuments(true);
  }

  private async loadDocuments(showSkeleton = false): Promise<void> {
    const id = this.selectedId();
    if (!id) return;
    if (showSkeleton) this.loadingDocs.set(true);
    try { this.documents.set(await this.api.documents(id)); }
    catch (e) { this.toast.error('Could not load documents', e); }
    finally { this.loadingDocs.set(false); }
  }

  protected async uploadFiles(files: File[]): Promise<void> {
    const projectId = this.selectedId();
    if (!projectId || this.uploading() || files.length === 0) return;
    this.uploading.set(true);
    this.uploadProgress.set(0);
    this.batchErrors.set([]);
    try {
      const res = await this.api.uploadDocumentsBatch(projectId, files, pct => this.uploadProgress.set(pct));
      this.dropzone()?.clearQueue();
      if (res.uploadedCount > 0) {
        this.toast.success(
          `${res.uploadedCount}/${res.totalFiles} documents uploaded`,
          `${res.totalChunks} chunks · ${res.totalImages} visuals indexed`
        );
      }
      const allWarnings = res.results.flatMap(r => r.warnings ?? []);
      if (allWarnings.length > 0) {
        this.toast.info('Document warnings', allWarnings.slice(0, 3).join(' '));
      }
      if (res.errors.length > 0) {
        this.batchErrors.set(res.errors);
        this.toast.error(`${res.failedCount} file(s) failed`, res.errors[0].error);
      }
      await Promise.all([this.loadDocuments(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Batch upload failed', e);
    } finally {
      this.uploading.set(false);
      this.uploadProgress.set(null);
      this.uploadsVersion.update(v => v + 1);
    }
  }

  protected async openInspector(preselectDoc?: string): Promise<void> {
    const projectId = this.selectedId();
    if (!projectId) return;
    this.inspectorOpen.set(true);
    this.inspectorTab.set('chunks');
    this.chunkQuery.set('');
    this.chunkDoc.set(preselectDoc ?? '');
    this.expanded.set({});
    this.loadingInspector.set(true);
    try {
      const [chunks, images] = await Promise.all([
        this.api.projectChunks(projectId),
        this.api.projectImages(projectId)
      ]);
      this.chunks.set(chunks);
      this.images.set(images);
    } catch (e) {
      this.toast.error('Could not load document chunks', e);
    } finally {
      this.loadingInspector.set(false);
    }
  }

  protected toggleChunk(id: number): void { this.expanded.update(x => ({ ...x, [id]: !x[id] })); }
  protected zoom(url: string, caption: string): void { this.zoomSrc.set(url); this.zoomCaption.set(caption); }

  protected async syncVectors(): Promise<void> {
    const id = this.selectedId();
    if (!id || this.syncingVectors()) return;
    this.syncingVectors.set(true);
    try {
      const res = await this.api.syncProjectVectors(id);
      this.toast.success('Qdrant synced', `${res.syncedChunks} chunks synced (${res.totalPoints} total vectors)`);
    } catch (e) {
      this.toast.error('Qdrant sync failed', e);
    } finally {
      this.syncingVectors.set(false);
    }
  }

  protected async reindexProject(): Promise<void> {
    const id = this.selectedId();
    if (!id || this.reindexing()) return;
    this.reindexing.set(true);
    try {
      const res = await this.api.reindexProjectDocuments(id);
      this.toast.success('Documents re-indexed', `${res.reindexedDocuments} docs · ${res.totalChunks} chunks · ${res.totalImages} visuals`);
      await Promise.all([this.loadDocuments(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
      if (this.inspectorOpen()) await this.openInspector(this.chunkDoc() || undefined);
    } catch (e) {
      this.toast.error('Re-index failed', e);
    } finally {
      this.reindexing.set(false);
    }
  }

  protected async reindexDoc(fileName: string): Promise<void> {
    const id = this.selectedId();
    if (!id || this.reindexing()) return;
    this.reindexing.set(true);
    try {
      const res = await this.api.reindexProjectDocuments(id, fileName);
      this.toast.success('Document re-indexed', `${fileName} · ${res.totalChunks} chunks · ${res.totalImages} visuals`);
      await Promise.all([this.loadDocuments(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
      if (this.inspectorOpen()) await this.openInspector(fileName);
    } catch (e) {
      this.toast.error('Re-index failed', e);
    } finally {
      this.reindexing.set(false);
    }
  }

  protected async removeDocument(d: ProjectDocument): Promise<void> {
    const projectId = this.selectedId();
    if (!projectId || !d.fileName) return;
    if (!await this.confirm.ask({
      title: `Remove "${d.fileName}"?`,
      message: `${d.chunkCount} chunks and ${d.imageCount} extracted visuals will be deleted from SQL and Qdrant.`,
      confirmLabel: 'Remove Document', danger: true
    })) return;

    this.removing.update(r => ({ ...r, [d.fileName!]: true }));
    try {
      await this.api.removeDocument(projectId, d.fileName);
      this.toast.success('Document removed', d.fileName);
      await Promise.all([this.loadDocuments(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
    } catch (e) {
      this.toast.error('Could not remove document', e);
    } finally {
      this.removing.update(r => ({ ...r, [d.fileName!]: false }));
    }
  }
}
