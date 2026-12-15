import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class LayoutService {
  /** Mobile/narrow sidebar visibility. */
  readonly navOpen = signal(false);
  /** Command palette (Ctrl/⌘ + K) visibility. */
  readonly paletteOpen = signal(false);

  toggleNav(): void {
    this.navOpen.update(v => !v);
  }

  closeNav(): void {
    this.navOpen.set(false);
  }

  openPalette(): void {
    this.paletteOpen.set(true);
  }

  closePalette(): void {
    this.paletteOpen.set(false);
  }
}
