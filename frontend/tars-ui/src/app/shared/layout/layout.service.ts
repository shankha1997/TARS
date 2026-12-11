import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class LayoutService {
  /** Mobile/narrow sidebar visibility. */
  readonly navOpen = signal(false);
  toggleNav() { this.navOpen.update(v => !v); }
  closeNav() { this.navOpen.set(false); }
}
