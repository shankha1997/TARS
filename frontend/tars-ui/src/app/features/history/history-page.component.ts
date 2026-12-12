import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { ConfirmService } from '../../core/confirm.service';
import { ChatImage, ChatSessionDetail, ChatSessionSummary, Project } from '../../core/models';
import { usePage } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ToastService } from '../../core/toast.service';
import { ChatMessageCardComponent } from '../../shared/chat-message-card.component';
import { EmptyStateComponent } from '../../shared/empty-state.component';
import { IconComponent } from '../../shared/icon.component';
import { LightboxComponent } from '../../shared/lightbox.component';
import { SkeletonComponent } from '../../shared/skeleton.component';
import { FullDatePipe, TimeAgoPipe } from '../../shared/time-ago.pipe';

@Component({
  selector: 'app-history-page',
  imports: [FormsModule, RouterLink, ChatMessageCardComponent, EmptyStateComponent, IconComponent, LightboxComponent, SkeletonComponent, TimeAgoPipe, FullDatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page">
      <div class="page-intro">
        <h1>Chat History</h1>
        <p>Inspect saved Playground and External API conversations, replay extracted SOP/BRD visuals with freshly signed links, rename or delete threads, and resume any session in Playground.</p>
      </div>

      <!-- Filter Bar -->
      <div class="card filter-bar">
        <div class="input-wrap grow" style="min-width:220px">
          <input class="input" [(ngModel)]="search" (ngModelChange)="reload()" placeholder="Search session titles or messages…" aria-label="Search chat history" />
          <span class="input-action muted" style="right:12px"><app-icon name="search" [size]="14" /></span>
        </div>

        <select class="select filter-sel" [(ngModel)]="projectFilter" (ngModelChange)="reload()" aria-label="Filter by project">
          <option [ngValue]="null">All Projects</option>
          @for (p of projects(); track p.projectId) {
            <option [ngValue]="p.projectId">{{ p.projectCode }} — {{ p.projectName }}</option>
          }
        </select>

        <select class="select filter-sel" [(ngModel)]="sourceFilter" (ngModelChange)="reload()" aria-label="Filter by source">
          <option value="">All Sources</option>
          <option value="Playground">Playground</option>
          <option value="ExternalApi">External API</option>
        </select>

        @if (sessions().length > 0) {
          <button type="button" class="btn btn-danger btn-sm" (click)="clearHistory()">
            <app-icon name="trash" [size]="13" /> Clear History
          </button>
        }
      </div>

      @if (loading()) {
        <div class="card"><app-skeleton [rows]="5" /></div>
      } @else if (sessions().length === 0) {
        <div class="card">
          <app-empty-state icon="history" title="No chat sessions recorded"
            description="Conversations from the Chat Playground and external /api/v1/projects/{slug}/chat calls appear here automatically.">
            <a class="btn btn-primary" routerLink="/playground"><app-icon name="messageSquare" /> Open Chat Playground</a>
          </app-empty-state>
        </div>
      } @else {
        <div class="split-layout">
          <!-- Left Master List -->
          <aside class="card session-pane">
            <div class="card-header">
              <div class="card-title tnum">{{ totalCount() }} {{ totalCount() === 1 ? 'Session' : 'Sessions' }}</div>
            </div>
            <div class="session-list">
              @for (s of sessions(); track s.sessionId) {
                <button type="button" class="session-item" [class.active]="selected()?.session?.sessionId === s.sessionId" (click)="openSession(s)">
                  <div class="session-top">
                    <span class="code-chip">{{ s.projectCode }}</span>
                    <span class="pill" [class.accent]="s.source === 'Playground'" [class.indigo]="s.source === 'ExternalApi'">{{ s.source }}</span>
                    <span class="xs muted tnum spacer" style="text-align:right">{{ s.updatedAt | timeAgo }}</span>
                  </div>
                  <div class="session-title truncate" [title]="s.title">{{ s.title }}</div>
                  <div class="session-meta xs muted tnum">
                    <span>{{ s.modelUsed }}</span>
                    <span>· {{ s.messageCount }} msgs</span>
                    <span>· {{ s.totalTokens }} tok</span>
                  </div>
                </button>
              }
            </div>
          </aside>

          <!-- Right Detail Replay -->
          <section class="card detail-pane">
            @if (loadingDetail()) {
              <app-skeleton [rows]="4" />
            } @else if (selected(); as detail) {
              <div class="card-header">
                <div class="grow" style="min-width:0">
                  @if (renaming()) {
                    <form class="rename-row" (submit)="$event.preventDefault(); saveRename(detail.session.sessionId)">
                      <input class="input" [(ngModel)]="renameDraft" name="renameDraft" aria-label="Session title" />
                      <button type="submit" class="btn btn-primary btn-sm">Save</button>
                      <button type="button" class="btn btn-secondary btn-sm" (click)="renaming.set(false)">Cancel</button>
                    </form>
                  } @else {
                    <div class="card-title truncate">{{ detail.session.title }}</div>
                    <div class="card-subtitle tnum">
                      {{ detail.session.projectName }} · {{ detail.session.source }} · {{ detail.session.createdAt | fullDate }}
                    </div>
                  }
                </div>
                <div class="detail-actions">
                  <button type="button" class="btn btn-primary btn-sm" (click)="continueInPlayground(detail)">
                    <app-icon name="messageSquare" [size]="13" /> Continue in Playground
                  </button>
                  <button type="button" class="btn btn-secondary btn-sm" (click)="startRename(detail.session)">
                    <app-icon name="pencil" [size]="13" /> Rename
                  </button>
                  <button type="button" class="btn btn-danger btn-icon btn-sm" (click)="deleteSession(detail.session)" aria-label="Delete session">
                    <app-icon name="trash" [size]="13" />
                  </button>
                </div>
              </div>

              <div class="card-body">
                <div class="chat-stream">
                  @for (m of detail.messages; track m.messageId) {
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
                      (zoomImage)="zoom($event)" />
                  }
                </div>
              </div>
            } @else {
              <app-empty-state icon="messageSquare" title="Select a conversation"
                description="Choose any chat session on the left to inspect its full transcript, visual figures, and citations." />
            }
          </section>
        </div>
      }
    </div>

    <app-lightbox [src]="zoomSrc()" [caption]="zoomCaption()" (closed)="zoomSrc.set(null)" />
  `,
  styles: [`
    .filter-bar { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 12px 14px; margin-bottom: 16px; }
    .filter-sel { width: auto; min-width: 170px; }
    .split-layout { display: grid; grid-template-columns: 350px minmax(0, 1fr); gap: 16px; align-items: start; }
    .session-pane { overflow: hidden; }
    .session-list { display: flex; flex-direction: column; max-height: 70vh; overflow-y: auto; }
    .session-item { text-align: left; background: transparent; border: 0; border-bottom: 1px solid var(--border); padding: 12px 14px; cursor: pointer; color: inherit; font: inherit; transition: background var(--dur-fast); }
    .session-item:hover { background: var(--surface-hover); }
    .session-item.active { background: var(--accent-softer); border-left: 3px solid var(--accent); padding-left: 11px; }
    .session-top { display: flex; align-items: center; gap: 6px; margin-bottom: 6px; }
    .session-title { font-weight: 600; font-size: 13.5px; color: var(--ink); }
    .session-meta { display: flex; gap: 6px; margin-top: 4px; flex-wrap: wrap; }
    .detail-actions { display: flex; gap: 6px; flex-wrap: wrap; }
    .rename-row { display: flex; gap: 6px; align-items: center; }
    @media (max-width: 980px) { .split-layout { grid-template-columns: minmax(0, 1fr); } .session-list { max-height: 300px; } }
  `]
})
export class HistoryPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly status = inject(SetupStatusService);
  private readonly router = inject(Router);

  protected readonly loading = signal(true);
  protected readonly loadingDetail = signal(false);
  protected readonly projects = signal<Project[]>([]);
  protected readonly sessions = signal<ChatSessionSummary[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly selected = signal<ChatSessionDetail | null>(null);
  protected readonly renaming = signal(false);
  protected readonly zoomSrc = signal<string | null>(null);
  protected readonly zoomCaption = signal('');

  protected search = '';
  protected projectFilter: number | null = null;
  protected sourceFilter = '';
  protected renameDraft = '';

  constructor() {
    usePage({ section: 'Chat Studio', title: 'Chat History' });
    void this.init();
  }

  private async init(): Promise<void> {
    try {
      this.projects.set(await this.api.projects());
      await this.reload();
    } catch (e) {
      this.toast.error('Could not load chat history', e);
    } finally {
      this.loading.set(false);
    }
  }

  protected async reload(): Promise<void> {
    try {
      const page = await this.api.chatHistory({
        projectId: this.projectFilter,
        search: this.search,
        source: this.sourceFilter,
        pageSize: 50
      });
      this.sessions.set(page.items);
      this.totalCount.set(page.totalCount);
      if (page.items.length > 0 && (!this.selected() || !page.items.some(i => i.sessionId === this.selected()?.session.sessionId))) {
        await this.openSession(page.items[0]);
      } else if (page.items.length === 0) {
        this.selected.set(null);
      }
    } catch (e) {
      this.toast.error('Could not fetch chat sessions', e);
    }
  }

  protected async openSession(s: ChatSessionSummary): Promise<void> {
    this.renaming.set(false);
    this.loadingDetail.set(true);
    try {
      this.selected.set(await this.api.chatSession(s.sessionId));
    } catch (e) {
      this.toast.error('Could not load conversation', e);
    } finally {
      this.loadingDetail.set(false);
    }
  }

  protected startRename(s: ChatSessionSummary): void {
    this.renameDraft = s.title;
    this.renaming.set(true);
  }

  protected async saveRename(sessionId: string): Promise<void> {
    const title = this.renameDraft.trim();
    if (!title) return;
    try {
      await this.api.renameChatSession(sessionId, title);
      this.renaming.set(false);
      this.toast.success('Session renamed');
      await this.reload();
      const updated = await this.api.chatSession(sessionId);
      this.selected.set(updated);
    } catch (e) {
      this.toast.error('Rename failed', e);
    }
  }

  protected async deleteSession(s: ChatSessionSummary): Promise<void> {
    const ok = await this.confirm.ask({
      title: 'Delete chat session?',
      message: `Permanently delete "${s.title}" (${s.messageCount} messages)?`,
      confirmLabel: 'Delete Session',
      danger: true
    });
    if (!ok) return;
    try {
      await this.api.deleteChatSession(s.sessionId);
      this.toast.success('Session deleted');
      this.selected.set(null);
      await Promise.all([this.reload(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not delete session', e);
    }
  }

  protected async clearHistory(): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.projectFilter ? 'Clear project chat history?' : 'Clear all chat history?',
      message: 'This permanently removes all saved sessions and transcripts for the current project filter.',
      confirmLabel: 'Clear History',
      danger: true
    });
    if (!ok) return;
    try {
      const res = await this.api.clearChatHistory(this.projectFilter);
      this.toast.success('History cleared', `${res.deleted} sessions removed`);
      this.selected.set(null);
      await Promise.all([this.reload(), this.status.refresh()]);
    } catch (e) {
      this.toast.error('Could not clear history', e);
    }
  }

  protected continueInPlayground(detail: ChatSessionDetail): void {
    void this.router.navigate(['/playground', detail.session.projectCode], {
      queryParams: { sessionId: detail.session.sessionId }
    });
  }

  protected zoom(img: ChatImage): void {
    this.zoomSrc.set(img.url);
    this.zoomCaption.set(`${img.caption} — ${img.documentName} (p. ${img.pageNumber})`);
  }
}
