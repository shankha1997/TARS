import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ChatDocument, ChatImage, ChatSource, ChatUsage } from '../core/models';
import { IconComponent } from './icon.component';
import { TimeAgoPipe } from './time-ago.pipe';

@Component({
  selector: 'app-chat-message-card',
  imports: [IconComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (role() === 'user') {
      <article class="msg-bubble user fade-in">
        <div class="msg-head">
          <span class="xs strong">You</span>
          @if (createdAt()) { <span class="xs muted">{{ createdAt()! | timeAgo }}</span> }
        </div>
        <p class="msg-text">{{ content() }}</p>
      </article>
    } @else {
      <article class="msg-bubble assistant fade-in" [class.out-of-scope]="inScope() === false">
        <div class="msg-head">
          <div class="msg-badges">
            <span class="pill accent"><app-icon name="sparkles" [size]="11" /> TARS</span>
            @if (inScope() === false) {
              <span class="pill danger"><span class="dot"></span>Out of Scope · {{ reason() || 'Not Found' }}</span>
            } @else if (streaming() && statusPhase()) {
              <span class="pill info live"><span class="dot"></span>{{ phaseLabel() }}</span>
            } @else if (inScope() === true) {
              <span class="pill success"><span class="dot"></span>Grounded</span>
            }
            @if (modelUsed()) { <span class="code-chip">{{ modelUsed() }}</span> }
            @if (analysisMode()) { <span class="code-chip">{{ analysisMode() }}</span> }
          </div>
          @if (latencyMs() || usage()?.totalTokens) {
            <span class="xs muted tnum nowrap">
              @if (latencyMs()) { {{ latencyMs() }} ms }
              @if (usage()?.totalTokens) { · {{ usage()!.totalTokens }} tok }
            </span>
          }
        </div>

        @if (inScope() === false) {
          <div class="oos-note">
            <app-icon name="shield" [size]="15" />
            <span>Zero-Hallucination Guardrail: no matching evidence passed the strict similarity gate. Refusing to fabricate.</span>
          </div>
        }

        <div class="msg-text">
          {{ content() }}@if (streaming()) {<span class="streaming-cursor"></span>}
        </div>

        @if (steps().length > 0) {
          <ol class="step-list">
            @for (step of steps(); track $index; let idx = $index) {
              <li class="step-card">
                <span class="step-num">{{ idx + 1 }}</span>
                <div class="grow">
                  <div class="step-body">{{ step }}</div>
                  @if (stepImages(idx + 1).length > 0) {
                    <div class="step-figs">
                      @for (img of stepImages(idx + 1); track img.imageId) {
                        <button type="button" class="visual-card" (click)="zoomImage.emit(img)">
                          <img [src]="img.url" [alt]="img.caption" loading="lazy" />
                          <div class="visual-meta">
                            <div class="xs strong truncate">{{ img.caption }}</div>
                            <div class="xs muted truncate">{{ img.documentName }} · p. {{ img.pageNumber }}</div>
                          </div>
                        </button>
                      }
                    </div>
                  }
                </div>
              </li>
            }
          </ol>
        }

        @if (galleryImages().length > 0) {
          <div class="gallery-wrap">
            <div class="section-label" style="margin-top:14px">Visual SOP / BRD Reference Figures</div>
            <div class="visual-strip">
              @for (img of galleryImages(); track img.imageId) {
                <button type="button" class="visual-card" (click)="zoomImage.emit(img)">
                  <img [src]="img.url" [alt]="img.caption" loading="lazy" />
                  <div class="visual-meta">
                    <div class="xs strong truncate">{{ img.caption }}</div>
                    <div class="xs muted truncate">{{ img.documentName }} · p. {{ img.pageNumber }}</div>
                  </div>
                </button>
              }
            </div>
          </div>
        }

        @if (documents().length > 0) {
          <div class="doc-chips">
            @for (doc of documents(); track doc.fileName) {
              <a class="doc-chip" [href]="doc.url" target="_blank" rel="noopener">
                <app-icon name="download" [size]="13" />
                <span class="truncate">{{ doc.fileName }}</span>
                @if (doc.moduleName && doc.moduleName !== 'Project Knowledge') {
                  <span class="xs muted">({{ doc.moduleName }})</span>
                }
              </a>
            }
          </div>
        }

        @if (sources().length > 0 || topScore() !== null) {
          <details class="proof-box">
            <summary class="xs muted">
              Grounded Proof · {{ sources().length }} {{ sources().length === 1 ? 'citation' : 'citations' }}
              @if (topScore() !== null && topScore() !== undefined) { · top score {{ topScore()!.toFixed(3) }} }
            </summary>
            <ul class="source-list">
              @for (s of sources(); track $index) {
                <li class="source-item xs">
                  <span class="strong">[{{ s.documentName || s.moduleName }}@if (s.sectionTitle) { · {{ s.sectionTitle }}}@if (s.startPage) { · p. {{ s.startPage === s.endPage || !s.endPage ? s.startPage : s.startPage + '–' + s.endPage }}}]</span>
                  <span class="code-chip tnum">{{ s.score.toFixed(3) }}</span>
                </li>
              }
            </ul>
          </details>
        }
      </article>
    }
  `,
  styles: [`
    .msg-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; margin-bottom: 8px; }
    .msg-badges { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
    .msg-text { white-space: pre-wrap; line-height: 1.62; color: var(--ink); font-size: 13.5px; }
    .oos-note { display: flex; align-items: center; gap: 8px; padding: 8px 10px; margin-bottom: 10px; border-radius: var(--r-sm); background: var(--surface); border: 1px solid var(--danger-border); color: var(--danger); font-size: 12px; font-weight: 500; }
    .step-body { font-size: 13.5px; line-height: 1.55; color: var(--ink); }
    .step-figs { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 340px), 1fr)); gap: 10px; margin-top: 10px; }
    .doc-chips { display: flex; gap: 8px; flex-wrap: wrap; margin-top: 12px; }
    .doc-chip { display: inline-flex; align-items: center; gap: 6px; padding: 6px 10px; border-radius: var(--r-sm); background: var(--subtle); border: 1px solid var(--border-hover); color: var(--link); font-size: 12.5px; font-weight: 500; max-width: 100%; }
    .doc-chip:hover { border-color: var(--accent); text-decoration: none; }
    .proof-box { margin-top: 12px; padding-top: 10px; border-top: 1px solid var(--border); }
    .source-list { list-style: none; margin: 8px 0 0; padding: 0; display: flex; flex-direction: column; gap: 6px; }
    .source-item { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 6px 8px; border-radius: var(--r-xs); background: var(--subtle); border: 1px solid var(--border); color: var(--ink-2); }
  `]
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
    return this.images().filter(img => !hasSteps || !img.stepNumber || img.stepNumber < 1 || img.stepNumber > this.steps().length);
  });
}
