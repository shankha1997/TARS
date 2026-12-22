import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type ClayArtName = 'gemini' | 'database' | 'voice' | 'stream' | 'docs' | 'chart' | 'history' | 'gears';

/** Decorative animated clay illustration. Fills come from the gradients in app.component.html. */
@Component({
  selector: 'app-clay-art',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './clay-art.component.html',
  styleUrl: './clay-art.component.scss'
})
export class ClayArtComponent {
  readonly name = input.required<ClayArtName>();
}
