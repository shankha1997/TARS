import { ChangeDetectionStrategy, Component, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { BatchUploadError, Chunk, ModuleImage, Project, ProjectDocument } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { DrawerComponent } from '../../../shared/components/drawer/drawer.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { LightboxComponent } from '../../../shared/components/lightbox/lightbox.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';
import { BrdDropzoneComponent } from '../brd-dropzone/brd-dropzone.component';
import { BrdUploadHistoryComponent } from '../brd-upload-history/brd-upload-history.component';

@Component({
  selector: 'app-knowledge-page',
  imports: [
    ClayArtComponent, RouterLink,
    DrawerComponent,
    EmptyStateComponent,
    IconComponent,
    LightboxComponent,
    SkeletonComponent,
    TimeAgoPipe,
    BrdDropzoneComponent,
    BrdUploadHistoryComponent
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './knowledge-page.component.html',
  styleUrl: './knowledge-page.component.scss'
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
  protected readonly picked = signal<ReadonlySet<string>>(new Set());
  protected readonly bulkRemoving = signal(false);
  private readonly pickable = computed(() => this.documents().flatMap(d => (d.fileName ? [d.fileName] : [])));
  protected readonly allPicked = computed(() => this.pickable().length > 0 && this.pickable().every(f => this.picked().has(f)));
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
    return this.chunks().filter(
      c =>
        (!doc || c.documentName === doc) &&
        (!q || c.chunkText.toLowerCase().includes(q) || (c.sectionTitle ?? '').toLowerCase().includes(q))
    );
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
    this.picked.set(new Set());
    this.batchErrors.set([]);
    this.dropzone()?.clearQueue();
    if (updateUrl) void this.router.navigate([], { queryParams: { project: id }, replaceUrl: true });
    await this.loadDocuments(true);
  }

  private async loadDocuments(showSkeleton = false): Promise<void> {
    const id = this.selectedId();
    if (!id) return;
    if (showSkeleton) this.loadingDocs.set(true);
    try {
      this.documents.set(await this.api.documents(id));
    } catch (e) {
      this.toast.error('Could not load documents', e);
    } finally {
      this.loadingDocs.set(false);
    }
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

  protected toggleChunk(id: number): void {
    this.expanded.update(x => ({ ...x, [id]: !x[id] }));
  }

  protected zoom(url: string, caption: string): void {
    this.zoomSrc.set(url);
    this.zoomCaption.set(caption);
  }

  protected async syncVectors(): Promise<void> {
    const id = this.selectedId();
    if (!id || this.syncingVectors()) return;
    this.syncingVectors.set(true);
    try {
      const res = await this.api.syncProjectVectors(id);
      this.toast.success('pgvector synced', `${res.syncedChunks} chunks synced (${res.totalPoints} total vectors)`);
    } catch (e) {
      this.toast.error('pgvector sync failed', e);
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
    if (
      !(await this.confirm.ask({
        title: `Remove "${d.fileName}"?`,
        message: `${d.chunkCount} chunks and ${d.imageCount} extracted visuals will be deleted from Supabase Postgres, pgvector, and Storage.`,
        confirmLabel: 'Remove Document',
        danger: true
      }))
    ) {
      return;
    }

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

  protected togglePick(fileName: string): void {
    this.picked.update(s => {
      const next = new Set(s);
      if (!next.delete(fileName)) next.add(fileName);
      return next;
    });
  }

  protected toggleAll(): void {
    this.picked.set(this.allPicked() ? new Set() : new Set(this.pickable()));
  }

  protected async removeAll(): Promise<void> {
    const before = this.picked();
    this.picked.set(new Set(this.pickable()));
    if (!(await this.removeSelected())) this.picked.set(before);
  }

  /** Returns false when nothing was attempted (cancelled or nothing ticked). */
  protected async removeSelected(): Promise<boolean> {
    const projectId = this.selectedId();
    const docs = this.documents().filter(d => d.fileName && this.picked().has(d.fileName));
    if (!projectId || docs.length === 0 || this.bulkRemoving()) return false;
    const chunks = docs.reduce((n, d) => n + d.chunkCount, 0);
    const visuals = docs.reduce((n, d) => n + d.imageCount, 0);
    if (
      !(await this.confirm.ask({
        title: `Remove ${docs.length} ${docs.length === 1 ? 'document' : 'documents'}?`,
        message: `${chunks} chunks and ${visuals} extracted visuals will be deleted from Supabase Postgres, pgvector, and Storage. This cannot be undone.`,
        confirmLabel: `Remove ${docs.length}`,
        danger: true
      }))
    ) {
      return false;
    }

    this.bulkRemoving.set(true);
    const failed: string[] = [];
    // Sequential on purpose: reuses the single-delete endpoint without hammering Storage.
    for (const d of docs) {
      try {
        await this.api.removeDocument(projectId, d.fileName!);
      } catch {
        failed.push(d.fileName!);
      }
    }
    const removed = docs.length - failed.length;
    if (failed.length === 0) this.toast.success('Documents removed', `${removed} ${removed === 1 ? 'document' : 'documents'}`);
    else this.toast.error(`Removed ${removed} of ${docs.length}`, new Error(`Failed: ${failed.join(', ')}`));
    this.picked.set(new Set(failed));
    try {
      await Promise.all([this.loadDocuments(), this.status.refresh()]);
      this.uploadsVersion.update(v => v + 1);
    } finally {
      this.bulkRemoving.set(false);
    }
    return true;
  }
}
