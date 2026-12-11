import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { SetupStatusService } from '../../core/setup-status.service';
import { LayoutService } from './layout.service';
import { SidebarComponent } from './sidebar.component';
import { TopbarComponent } from './topbar.component';

/**
 * App frame (Neemo layout): the sidebar sits on the window "chrome" colour and the
 * content is a rounded panel floating beside it. Only the panel's content area
 * scrolls, so the sidebar and top bar never move and the scrollbar stays inside the panel.
 */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, SidebarComponent, TopbarComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'layout.closeNav()' },
  template: `
    <app-sidebar class="sidebar" [class.open]="layout.navOpen()" />
    <div class="nav-backdrop" [class.open]="layout.navOpen()" (click)="layout.closeNav()"></div>
    <div class="panel">
      <app-topbar />
      <main #scroller class="content"><router-outlet /></main>
    </div>
  `,
  styles: [`
    :host { display: flex; height: 100vh; height: 100dvh; overflow: hidden; background: var(--chrome); }
    .sidebar { flex: none; width: var(--sidebar-w); height: 100%; z-index: 40; }
    .panel {
      flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; overflow: hidden;
      margin: var(--panel-gap) var(--panel-gap) var(--panel-gap) 0;
      background: var(--canvas); border: 1px solid var(--border); border-radius: var(--r-lg); box-shadow: var(--shadow-card);
    }
    .content { flex: 1 1 auto; min-height: 0; overflow-y: auto; overflow-x: hidden; scrollbar-gutter: stable; overscroll-behavior: contain; }
    .nav-backdrop { display: none; }
    @media (max-width: 1024px) {
      .sidebar { position: fixed; inset: 0 auto 0 0; transform: translateX(-100%); visibility: hidden; transition: transform var(--dur) var(--ease-out), visibility 0s linear var(--dur); }
      .sidebar.open { transform: none; visibility: visible; box-shadow: var(--shadow-overlay); transition: transform var(--dur) var(--ease-out), visibility 0s; }
      .panel { margin: 0; border: 0; border-radius: 0; box-shadow: none; }
      .nav-backdrop { display: block; position: fixed; inset: 0; background: var(--scrim); z-index: 35; opacity: 0; pointer-events: none; transition: opacity var(--dur) var(--ease); }
      .nav-backdrop.open { opacity: 1; pointer-events: auto; }
    }
  `]
})
export class ShellComponent {
  protected readonly layout = inject(LayoutService);
  private readonly status = inject(SetupStatusService);
  private readonly scroller = viewChild.required<ElementRef<HTMLElement>>('scroller');

  constructor() {
    void this.status.refresh();
    const timer = setInterval(() => void this.status.refresh(), 15000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));

    // The window no longer scrolls (the panel does), so the router's own scroll reset
    // does not reach it: go back to the top on every new page, keep position on query-only changes.
    let lastPath = '';
    inject(Router).events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(e => {
      const path = e.urlAfterRedirects.split('?')[0];
      if (path !== lastPath) this.scroller().nativeElement.scrollTo({ top: 0 });
      lastPath = path;
    });
  }
}
