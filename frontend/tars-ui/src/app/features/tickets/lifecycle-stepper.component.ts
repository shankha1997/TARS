import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { SupportTicket } from '../../core/models';
import { IconComponent } from '../../shared/icon.component';

type StepState = 'done' | 'current' | 'upcoming' | 'failed' | 'warn';
interface Step { label: string; state: StepState; }

/** Horizontal lifecycle stepper; the track depends on triage type and action type. */
@Component({
  selector: 'app-lifecycle-stepper',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ol class="stepper">
      @for (s of steps(); track s.label; let last = $last) {
        <li [class]="s.state">
          <span class="node">
            @switch (s.state) {
              @case ('done') { <app-icon name="check" [size]="12" [stroke]="3" /> }
              @case ('failed') { <app-icon name="x" [size]="12" [stroke]="3" /> }
              @case ('warn') { <app-icon name="alert" [size]="12" [stroke]="2.5" /> }
              @case ('current') { <span class="pulse"></span> }
            }
          </span>
          <span class="label">{{ s.label }}</span>
          @if (!last) { <span class="bar"></span> }
        </li>
      }
    </ol>
  `,
  styles: [`
    .stepper { list-style: none; margin: 0; padding: 0; display: flex; }
    li { flex: 1; position: relative; display: flex; flex-direction: column; align-items: flex-start; gap: 8px; min-width: 0; }
    .node { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; background: var(--surface); border: 1.5px solid var(--border-hover); color: var(--on-accent); z-index: 1; }
    .label { font-size: 12px; font-weight: 500; color: var(--ink-3); padding-right: 8px; }
    .bar { position: absolute; top: 10px; left: 26px; right: 4px; height: 2px; background: var(--border); border-radius: 2px; }
    .done .node { background: var(--success); border-color: var(--success); }
    .done .label { color: var(--ink); }
    .done .bar { background: var(--success-border); }
    .current .node { border-color: var(--focus); }
    .current .label { color: var(--focus); font-weight: 600; }
    .pulse { width: 8px; height: 8px; border-radius: 50%; background: var(--focus); animation: pulse 1.4s ease-in-out infinite; }
    .failed .node { background: var(--danger); border-color: var(--danger); }
    .failed .label { color: var(--danger); font-weight: 600; }
    .warn .node { background: var(--warning-dot); border-color: var(--warning-dot); }
    .warn .label { color: var(--warning); font-weight: 600; }
    @media (max-width: 720px) { .stepper { flex-direction: column; gap: 10px; } li { flex-direction: row; align-items: center; } .bar { display: none; } }
  `]
})
export class LifecycleStepperComponent {
  readonly ticket = input.required<SupportTicket>();

  protected readonly steps = computed<Step[]>(() => {
    const t = this.ticket();
    const s = t.status;
    const build = (labels: string[], index: number, endState: StepState = 'current'): Step[] =>
      labels.map((label, i) => ({ label, state: i < index ? 'done' : i === index ? endState : 'upcoming' }));
    /** Escalated is not "Resolved, failed": the last step is named for what actually happened. */
    const withEnd = (labels: string[], end: string): string[] => [...labels.slice(0, -1), end];

    if (!t.triageType) return build(['Received', 'Analyzing', 'Triaged'], s === 'New' ? 0 : 1, s === 'Error' ? 'failed' : 'current');
    if (t.triageType === 'ExpectedBehavior') return build(['Received', 'Analyzed vs BRD', 'Closed · as designed'], 3);
    if (t.triageType === 'ChangeRequest') return build(['Received', 'Analyzed vs BRD', 'Routed to Team Lead'], 3);
    if (t.triageType === 'SupportTool') return build(['Received', 'Analyzed', 'Support tool issue · closed'], 3);

    if (t.actionType === 'WriteDestructive') {
      const labels = ['Received', 'Analyzed', 'Awaiting fix', 'Dev confirmed', 'Reporter confirmed', 'Resolved'];
      switch (s) {
        case 'AwaitingFix': return build(labels, 2);
        case 'NeedsMoreInfo': return build(labels, 2, 'warn');
        case 'RetestQueued': return build(labels, 3);
        case 'PendingUserConfirm': return build(labels, 4);
        case 'Closed': return build(labels, 6);
        case 'Escalated': return build(withEnd(labels, 'Escalated to lead'), 5, 'failed');
        case 'WontFix': return build(labels, 2, 'failed');
        case 'Error': return build(labels, 1, 'failed');
        default: return build(labels, 1);
      }
    }

    if (s === 'NoIssueFound') return build(['Received', 'Analyzed', 'Verified by agent', 'No issue found · closed'], 4);

    const labels = ['Received', 'Analyzed', 'Reproduced', 'Awaiting fix', 'Retest', 'Resolved'];
    switch (s) {
      case 'Reproducing': return build(labels, 2);
      case 'NeedsMoreInfo': return build(labels, 2, 'warn');
      case 'AwaitingFix': return build(labels, 3);
      case 'RetestQueued':
      case 'Retesting': return build(labels, 4);
      case 'Closed': return build(labels, 6);
      case 'Escalated': return build(withEnd(labels, 'Escalated to lead'), 5, 'failed');
      case 'WontFix': return build(labels, 3, 'failed');
      case 'Error': return build(labels, 1, 'failed');
      default: return build(labels, 1);
    }
  });
}
