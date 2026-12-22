import { ChangeDetectionStrategy, Component, computed, input, linkedSignal, output, signal } from '@angular/core';
import { ChatDocument, ChatImage, ChatSource, ChatUsage, Narration } from '../../../../domain/models';
import { TimeAgoPipe } from '../../pipes/time-ago.pipe';
import { AnswerPlayerComponent } from '../answer-player/answer-player.component';
import { IconComponent } from '../icon/icon.component';

export interface ProseRun {
  kind: 'text' | 'bold' | 'code';
  text: string;
}

export interface ProseBlock {
  kind: 'heading' | 'list' | 'paragraph';
  runs?: ProseRun[];
  items?: ProseRun[][];
}

export interface ParsedStep {
  tag: string | null;
  showTag: boolean;
  body: string;
}

function parseInlineRuns(text: string): ProseRun[] {
  const runs: ProseRun[] = [];
  const rx = /(\*\*[^*\n]+\*\*|`[^`\n]+`)/g;
  let last = 0;
  let match: RegExpExecArray | null;
  while ((match = rx.exec(text)) !== null) {
    if (match.index > last) {
      runs.push({ kind: 'text', text: text.slice(last, match.index) });
    }
    const token = match[0];
    if (token.startsWith('**') && token.endsWith('**')) {
      runs.push({ kind: 'bold', text: token.slice(2, -2) });
    } else if (token.startsWith('`') && token.endsWith('`')) {
      runs.push({ kind: 'code', text: token.slice(1, -1) });
    } else {
      runs.push({ kind: 'text', text: token });
    }
    last = rx.lastIndex;
  }
  if (last < text.length) {
    runs.push({ kind: 'text', text: text.slice(last) });
  }
  return runs.length > 0 ? runs : [{ kind: 'text', text }];
}

function parseProseBlocks(raw: string): ProseBlock[] {
  const normalized = raw.replace(/\r\n/g, '\n').trim();
  if (!normalized) return [];

  const blocks: ProseBlock[] = [];
  let paraLines: string[] = [];
  let listItems: ProseRun[][] = [];

  const flushPara = () => {
    if (paraLines.length === 0) return;
    blocks.push({ kind: 'paragraph', runs: parseInlineRuns(paraLines.join('\n')) });
    paraLines = [];
  };

  const flushList = () => {
    if (listItems.length === 0) return;
    blocks.push({ kind: 'list', items: listItems });
    listItems = [];
  };

  for (const line of normalized.split('\n')) {
    const trimmed = line.trim();
    if (!trimmed) {
      flushPara();
      flushList();
      continue;
    }

    const headingMatch = /^#{1,4}\s+(.+)$/.exec(trimmed);
    if (headingMatch) {
      flushPara();
      flushList();
      blocks.push({ kind: 'heading', runs: parseInlineRuns(headingMatch[1].trim()) });
      continue;
    }

    const bulletMatch = /^(?:[-*•])\s+(.+)$/.exec(trimmed);
    if (bulletMatch) {
      flushPara();
      listItems.push(parseInlineRuns(bulletMatch[1].trim()));
      continue;
    }

    flushList();
    paraLines.push(trimmed);
  }

  flushPara();
  flushList();
  return blocks;
}

@Component({
  selector: 'app-chat-message-card',
  imports: [AnswerPlayerComponent, IconComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './chat-message-card.component.html',
  styleUrl: './chat-message-card.component.scss'
})
export class ChatMessageCardComponent {
  readonly role = input.required<'user' | 'assistant' | string>();
  readonly content = input('');
  readonly steps = input<string[]>([]);
  readonly images = input<ChatImage[]>([]);
  readonly sources = input<ChatSource[]>([]);
  readonly documents = input<ChatDocument[]>([]);
  readonly inScope = input<boolean | null>(null);
  readonly reason = input<string | null>(null);
  readonly topScore = input<number | null | undefined>(null);
  readonly modelUsed = input<string | null>(null);
  readonly analysisMode = input<string | null>(null);
  readonly usage = input<ChatUsage | null>(null);
  readonly latencyMs = input<number | null>(null);
  readonly createdAt = input<string | null>(null);
  readonly streaming = input(false);
  readonly statusPhase = input<string | null>(null);
  /** Saved message identity + ElevenLabs flag: together they enable the Listen button (spec answer-narration.md). */
  readonly sessionId = input<string | null>(null);
  readonly messageId = input<number | null>(null);
  readonly voiceEnabled = input(false);
  /** Voice requested with the question: waiting for the audio, then the audio itself (opens the player). */
  readonly voicePending = input(false);
  readonly narration = input<Narration | null>(null);
  readonly zoomImage = output<ChatImage>();

  protected readonly copied = signal(false);
  protected readonly playerOpen = linkedSignal(() => !!this.narration());

  protected readonly canNarrate = computed(
    () =>
      this.voiceEnabled() &&
      !this.streaming() &&
      this.inScope() === true &&
      !!this.sessionId() &&
      (this.messageId() ?? 0) > 0 &&
      (!!this.content().trim() || this.steps().length > 0)
  );

  protected readonly phaseLabel = computed(() => {
    const p = this.statusPhase();
    if (p === 'searching') return 'Searching Supabase vectors…';
    if (p === 'synthesizing' || p === 'writing') return 'Synthesizing grounded steps…';
    return 'Thinking…';
  });

  protected readonly proseBlocks = computed(() => parseProseBlocks(this.content()));

  protected readonly parsedSteps = computed<ParsedStep[]>(() => {
    let prevTag: string | null = null;
    return this.steps().map((raw, idx) => {
      const m = /^\[([^\]]{2,64})\]\s*(.+)$/.exec(raw.trim());
      const tag = m ? m[1].trim() : null;
      // the badge already shows the number, so drop a leading "3." / "3)" / "Step 3:" from the text
      const body = (m ? m[2].trim() : raw.trim()).replace(/^(?:step\s*)?\d{1,3}\s*[.):]\s+/i, '');
      const showTag = tag !== null && (idx === 0 || tag !== prevTag);
      prevTag = tag;
      return { tag, showTag, body };
    });
  });

  protected readonly isThinkingEmpty = computed(
    () => this.streaming() && !this.content().trim() && this.steps().length === 0
  );

  protected stepImages(stepNumber: number): ChatImage[] {
    if (this.steps().length === 0) return [];
    return this.images().filter(img => img.stepNumber === stepNumber);
  }

  protected readonly galleryImages = computed(() => {
    const hasSteps = this.steps().length > 0;
    return this.images().filter(
      img => !hasSteps || !img.stepNumber || img.stepNumber < 1 || img.stepNumber > this.steps().length
    );
  });

  protected async copyAnswer(): Promise<void> {
    const parts: string[] = [];
    if (this.content().trim()) parts.push(this.content().trim());
    if (this.steps().length > 0) {
      parts.push(this.steps().map((s, i) => `${i + 1}. ${s}`).join('\n'));
    }
    const text = parts.join('\n\n');
    if (!text || typeof navigator === 'undefined' || !navigator.clipboard) return;
    try {
      await navigator.clipboard.writeText(text);
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 1800);
    } catch {
      // Clipboard API may be blocked in non-secure contexts
    }
  }
}
