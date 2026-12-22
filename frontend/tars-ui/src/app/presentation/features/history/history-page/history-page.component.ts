import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { usePage } from '../../../../core/services/page.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
import { ToastService } from '../../../../core/services/toast.service';
import { ChatImage, ChatSessionDetail, ChatSessionSummary, Project } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { ClayArtComponent } from '../../../shared/components/clay-art/clay-art.component';
import { ChatMessageCardComponent } from '../../../shared/components/chat-message-card/chat-message-card.component';
import { EmptyStateComponent } from '../../../shared/components/empty-state/empty-state.component';
import { IconComponent } from '../../../shared/components/icon/icon.component';
import { LightboxComponent } from '../../../shared/components/lightbox/lightbox.component';
import { SkeletonComponent } from '../../../shared/components/skeleton/skeleton.component';
import { FullDatePipe, TimeAgoPipe } from '../../../shared/pipes/time-ago.pipe';

@Component({
  selector: 'app-history-page',
  imports: [
    ClayArtComponent, FormsModule,
    RouterLink,
    ChatMessageCardComponent,
    EmptyStateComponent,
    IconComponent,
    LightboxComponent,
    SkeletonComponent,
    TimeAgoPipe,
    FullDatePipe
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './history-page.component.html',
  styleUrl: './history-page.component.scss'
})
export class HistoryPageComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  protected readonly status = inject(SetupStatusService);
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
      if (
        page.items.length > 0 &&
        (!this.selected() || !page.items.some(i => i.sessionId === this.selected()?.session.sessionId))
      ) {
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
