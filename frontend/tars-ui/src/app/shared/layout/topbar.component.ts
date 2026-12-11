import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { PageService } from '../../core/page.service';
import { SetupStatusService } from '../../core/setup-status.service';
import { ThemeService } from '../../core/theme.service';
import { IconComponent } from '../icon.component';
import { LayoutService } from './layout.service';

@Component({
  selector: 'app-topbar',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button class="btn btn-ghost btn-icon menu" (click)="layout.toggleNav()" aria-label="Toggle navigation">
      <app-icon name="menu" />
    </button>
    <div class="crumbs grow">
      @if (page.header().section) { <span class="muted">{{ page.header().section }}</span><app-icon name="chevronRight" [size]="14" class="muted" /> }
      <h1 class="truncate">{{ page.header().title }}</h1>
    </div>
    <div class="status small">
      @if (status.offline()) {
        <span class="dot off"></span><span class="secondary">API unreachable</span>
      } @else if (status.summary(); as s) {
        <span class="dot"></span>
        <span class="secondary tnum">{{ s.projects }} {{ s.projects === 1 ? 'project' : 'projects' }} · {{ s.modules }} {{ s.modules === 1 ? 'module' : 'modules' }} · {{ s.openTickets }} open</span>
      }
    </div>
    <button class="btn btn-ghost btn-icon" (click)="theme.toggle()"
            [attr.aria-label]="theme.theme() === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'"
            [title]="theme.theme() === 'dark' ? 'Light theme' : 'Dark theme'">
      <app-icon [name]="theme.theme() === 'dark' ? 'sun' : 'moon'" />
    </button>
    @if (page.header().action; as a) {
      <button class="btn btn-primary action" [disabled]="a.disabled" (click)="a.run()" [attr.aria-label]="a.label">
        @if (a.icon) { <app-icon [name]="a.icon" /> }
        <span class="action-label">{{ a.label }}</span>
      </button>
    }
  `,
  styles: [`
    :host { flex: none; height: var(--topbar-h); display: flex; align-items: center; gap: 10px; padding: 0 20px 0 24px; background: var(--topbar-glass); backdrop-filter: saturate(160%) blur(10px); -webkit-backdrop-filter: saturate(160%) blur(10px); border-bottom: 1px solid var(--border); position: relative; z-index: 30; }
    .crumbs { display: flex; align-items: center; gap: 8px; min-width: 0; font-size: 13.5px; }
    .crumbs > span { white-space: nowrap; }
    h1 { font-size: 15px; font-weight: 700; min-width: 0; }
    .status { display: flex; align-items: center; gap: 8px; padding: 0 12px; height: 30px; border: 1px solid var(--border); border-radius: var(--r-full); background: var(--surface); white-space: nowrap; }
    .dot { width: 7px; height: 7px; border-radius: 50%; background: var(--success-dot); box-shadow: 0 0 0 3px var(--success-bg); flex: none; }
    .dot.off { background: var(--danger-dot); box-shadow: 0 0 0 3px var(--danger-bg); }
    .menu { display: none; }
    @media (max-width: 1024px) { .menu { display: inline-flex; } :host { padding: 0 12px; gap: 8px; } }
    @media (max-width: 860px) { .status { display: none; } }
    @media (max-width: 560px) { .action { width: 34px; padding: 0; } .action-label { display: none; } .crumbs > span, .crumbs > app-icon { display: none !important; } }
  `]
})
export class TopbarComponent {
  protected readonly page = inject(PageService);
  protected readonly status = inject(SetupStatusService);
  protected readonly layout = inject(LayoutService);
  protected readonly theme = inject(ThemeService);
}
