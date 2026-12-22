import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconName } from '../../../../domain/models';
import { IconComponent } from '../icon/icon.component';

/** The TARS mascot: a clay nucleus with Gemini, Supabase and ElevenLabs orbiting it in CSS 3D. Scales with font-size. */
@Component({
  selector: 'app-atom-agent',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './atom-agent.component.html',
  styleUrl: './atom-agent.component.scss',
  host: { 'aria-hidden': 'true' }
})
export class AtomAgentComponent {
  readonly talking = input(false);
  protected readonly electrons: { icon: IconName; tone: string }[] = [
    { icon: 'sparkles', tone: 'e-yellow' },
    { icon: 'database', tone: 'e-green' },
    { icon: 'volume', tone: 'e-red' }
  ];
}
