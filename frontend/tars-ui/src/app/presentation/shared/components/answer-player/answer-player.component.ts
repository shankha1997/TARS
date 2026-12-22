import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  OnInit,
  inject,
  input,
  output,
  signal,
  viewChild
} from '@angular/core';
import { ToastService } from '../../../../core/services/toast.service';
import { ChatImage, Narration, NarrationSegment } from '../../../../domain/models';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { AtomAgentComponent } from '../atom-agent/atom-agent.component';
import { IconComponent } from '../icon/icon.component';

export interface NarrationFrame {
  segmentIndex: number;
  imageId: number | null;
}

/**
 * Which segment is being spoken at time t (seconds of real audio) and which image to show.
 * A segment with several images splits its time evenly; one with none keeps the last image shown,
 * or previews the first upcoming image before any has been shown (so the stage is never blank).
 */
export function pickFrame(segments: NarrationSegment[], t: number, scale = 1): NarrationFrame {
  if (segments.length === 0) return { segmentIndex: -1, imageId: null };
  let idx = 0;
  for (let i = 0; i < segments.length; i++) {
    if (segments[i].startSec * scale <= t) idx = i;
    else break;
  }
  const seg = segments[idx];
  if (seg.imageIds.length > 0) {
    const start = seg.startSec * scale;
    const end = (segments[idx + 1]?.startSec ?? seg.endSec) * scale;
    const slot = (end - start) / seg.imageIds.length;
    const k = slot > 0 ? Math.min(seg.imageIds.length - 1, Math.max(0, Math.floor((t - start) / slot))) : 0;
    return { segmentIndex: idx, imageId: seg.imageIds[k] };
  }
  for (let i = idx - 1; i >= 0; i--) {
    const ids = segments[i].imageIds;
    if (ids.length > 0) return { segmentIndex: idx, imageId: ids[ids.length - 1] };
  }
  const upcoming = segments.slice(idx + 1).find(s => s.imageIds.length > 0);
  return { segmentIndex: idx, imageId: upcoming?.imageIds[0] ?? null };
}

@Component({
  selector: 'app-answer-player',
  imports: [AtomAgentComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './answer-player.component.html',
  styleUrl: './answer-player.component.scss'
})
export class AnswerPlayerComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  readonly sessionId = input.required<string>();
  readonly messageId = input.required<number>();
  readonly images = input<ChatImage[]>([]);
  /** Audio that already arrived with the answer; without it the player asks the API. */
  readonly preloaded = input<Narration | null>(null);
  readonly closed = output<void>();

  private readonly audio = viewChild<ElementRef<HTMLAudioElement>>('audio');

  protected readonly loading = signal(true);
  protected readonly narration = signal<Narration | null>(null);
  protected readonly audioUrl = signal<string | null>(null);
  protected readonly time = signal(0);
  protected readonly audioDuration = signal(0);
  protected readonly playing = signal(false);
  /** Image ids whose URL failed (e.g. deleted by a re-index); they are left out instead of showing a broken icon. */
  protected readonly broken = signal<ReadonlySet<number>>(new Set());

  protected readonly segments = computed(() => this.narration()?.segments ?? []);
  protected readonly duration = computed(() => this.audioDuration() || this.narration()?.durationSec || 0);
  // Server times come from character timestamps; rescale if the decoded audio is a little longer/shorter.
  protected readonly scale = computed(() => {
    const server = this.narration()?.durationSec ?? 0;
    const real = this.audioDuration();
    return server > 0 && real > 0 ? real / server : 1;
  });
  protected readonly frame = computed(() => pickFrame(this.segments(), this.time(), this.scale()));
  protected readonly currentSegment = computed(() => this.segments()[this.frame().segmentIndex] ?? null);

  /** Images used by the narration, in first-shown order, with their (fresh) signed URLs. */
  protected readonly frameImages = computed(() => {
    const byId = new Map(this.images().map(i => [i.imageId, i]));
    const ids = [...new Set(this.segments().flatMap(s => s.imageIds))];
    return ids.map(id => byId.get(id)).filter((i): i is ChatImage => !!i && !this.broken().has(i.imageId));
  });

  protected markBroken(id: number): void {
    this.broken.update(s => new Set(s).add(id));
  }
  protected readonly currentImage = computed(() => this.frameImages().find(i => i.imageId === this.frame().imageId) ?? null);
  protected readonly progressPct = computed(() => (this.duration() > 0 ? (this.time() / this.duration()) * 100 : 0));

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const n = this.preloaded() ?? await this.api.narrate(this.sessionId(), this.messageId());
      this.audioUrl.set(`data:${n.contentType || 'audio/mpeg'};base64,${n.audioBase64}`);
      this.narration.set(n);
    } catch (e) {
      this.toast.error('Could not generate voice', e);
      this.closed.emit();
    } finally {
      this.loading.set(false);
    }
  }

  protected toggle(): void {
    const el = this.audio()?.nativeElement;
    if (!el) return;
    if (el.paused) void el.play().catch(() => this.playing.set(false));
    else el.pause();
  }

  protected seek(seconds: number): void {
    const el = this.audio()?.nativeElement;
    if (!el || !Number.isFinite(seconds)) return;
    el.currentTime = Math.max(0, Math.min(seconds, this.duration()));
    this.time.set(el.currentTime);
  }

  protected jumpTo(seg: NarrationSegment): void {
    this.seek(seg.startSec * this.scale());
    const el = this.audio()?.nativeElement;
    if (el?.paused) void el.play().catch(() => this.playing.set(false));
  }

  protected onTime(el: HTMLAudioElement): void {
    this.time.set(el.currentTime);
  }

  protected onMeta(el: HTMLAudioElement): void {
    if (Number.isFinite(el.duration)) this.audioDuration.set(el.duration);
  }

  protected close(): void {
    this.audio()?.nativeElement.pause();
    this.closed.emit();
  }

  protected segmentLabel(seg: NarrationSegment): string {
    return seg.stepNumber === 0 ? 'Overview' : `Step ${seg.stepNumber}`;
  }

  protected markerPct(seg: NarrationSegment): number {
    const d = this.duration();
    return d > 0 ? ((seg.startSec * this.scale()) / d) * 100 : 0;
  }

  protected clock(seconds: number): string {
    const s = Math.max(0, Math.floor(seconds));
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  }
}
