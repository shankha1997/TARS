import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ChatDocument, ChatImage, ChatSource, ChatUsage } from '../../../../domain/models';
import { TimeAgoPipe } from '../../pipes/time-ago.pipe';
import { IconComponent } from '../icon/icon.component';

@Component({
  selector: 'app-chat-message-card',
  imports: [IconComponent, TimeAgoPipe],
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
  readonly zoomImage = output<ChatImage>();

  protected readonly phaseLabel = computed(() => {
    const p = this.statusPhase();
    if (p === 'searching') return 'Searching Qdrant vectors…';
    if (p === 'synthesizing' || p === 'writing') return 'Synthesizing grounded steps…';
    return 'Thinking…';
  });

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
}
