import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { SetupStatusService } from '../../core/setup-status.service';
import { IconComponent, IconName } from '../icon.component';
import { LayoutService } from './layout.service';

interface NavItem { label: string; link: string; icon: IconName; count?: () => number | null; }

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a class="brand" routerLink="/projects" (click)="layout.closeNav()" aria-label="TARS home">
      <img class="logo" src="tars-logo.svg" width="34" height="34" alt="" />
      <div class="brand-text">
        <div class="brand-name">TARS</div>
        <div class="brand-sub">AI support · BRD triage · QA</div>
      </div>
    </a>

    <nav aria-label="Primary">
      @for (group of groups; track group.label) {
        <div class="group-label">{{ group.label }}</div>
        @for (item of group.items; track item.link) {
          <a class="nav-item" [routerLink]="item.link" routerLinkActive="active" (click)="layout.closeNav()">
            <app-icon [name]="item.icon" />
            <span class="grow truncate">{{ item.label }}</span>
            @if (item.count?.(); as n) { <span class="count-badge">{{ n }}</span> }
          </a>
        }
      }
    </nav>

    <div class="spacer"></div>

    @if (!status.setupDone()) {
      <div class="setup">
        <div class="row between">
          <span class="setup-title">Get started</span>
          <span class="xs muted tnum">{{ status.completed() }}/{{ status.steps().length }}</span>
        </div>
        <div class="progress"><i [style.width.%]="(status.completed() / status.steps().length) * 100"></i></div>
        @for (s of status.steps(); track s.key) {
          <a class="setup-step" [class.done]="s.done" [routerLink]="s.link" (click)="layout.closeNav()">
            <span class="tick">@if (s.done) { <app-icon name="check" [size]="11" [stroke]="3" /> }</span>
            {{ s.label }}
          </a>
        }
      </div>
    }

    <div class="env">
      @if (status.offline()) {
        <span class="pill danger"><span class="dot"></span>API offline</span>
      } @else if (status.summary(); as s) {
        <span class="pill" [class.success]="!s.mockGemini" [class.warning]="s.mockGemini"><span class="dot"></span>Gemini {{ s.mockGemini ? 'mock' : 'live' }}</span>
        <span class="pill" [class.success]="s.mailEnabled"><span class="dot"></span>Mail {{ s.mailEnabled ? 'on' : 'logged' }}</span>
      }
    </div>
  `,
  styles: [`
    :host { display: flex; flex-direction: column; height: 100%; padding: 14px 12px 12px; gap: 2px; background: var(--chrome); overflow-y: auto; overflow-x: hidden; }
    .brand { display: flex; align-items: center; gap: 10px; padding: 4px 8px 16px; color: var(--ink); text-decoration: none; border-radius: var(--r-sm); }
    .brand:hover { text-decoration: none; }
    .brand:focus-visible { outline: none; box-shadow: var(--focus-ring); }
    .logo { width: 34px; height: 34px; flex: none; filter: drop-shadow(0 3px 8px var(--accent-glow)); }
    .brand-text { min-width: 0; }
    .brand-name { font-weight: 700; font-size: 17px; letter-spacing: -0.02em; line-height: 1.15; }
    .brand-sub { font-size: 11.5px; color: var(--ink-3); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .group-label { font-size: 11px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; color: var(--ink-3); padding: 14px 10px 6px; }
    .nav-item { display: flex; align-items: center; gap: 10px; height: 36px; margin-bottom: 2px; padding: 0 10px; border-radius: var(--r-sm); color: var(--ink-2); font-weight: 500; font-size: 13.5px; text-decoration: none; transition: background var(--dur-fast) var(--ease), color var(--dur-fast) var(--ease); }
    .nav-item:hover { background: var(--subtle-2); color: var(--ink); text-decoration: none; }
    .nav-item:focus-visible { outline: none; box-shadow: var(--focus-ring); }
    .nav-item.active { background: var(--surface); color: var(--ink); font-weight: 600; box-shadow: var(--shadow-card); }
    .nav-item.active app-icon { color: var(--accent); }
    .nav-item.active .count-badge { background: var(--accent-soft); color: var(--accent); }
    .setup { border: 1px solid var(--border); border-radius: var(--r-md); padding: 12px; margin: 8px 0; background: var(--surface); }
    .setup-title { font-size: 12.5px; font-weight: 600; }
    .progress { height: 4px; border-radius: 4px; background: var(--subtle); margin: 8px 0 10px; overflow: hidden; }
    .progress i { display: block; height: 100%; background: var(--accent-gradient); border-radius: 4px; transition: width .3s var(--ease); }
    .setup-step { display: flex; align-items: center; gap: 8px; font-size: 12.5px; color: var(--ink-2); padding: 4px 0; text-decoration: none; }
    .setup-step:hover { color: var(--ink); text-decoration: none; }
    .setup-step.done { color: var(--ink-3); text-decoration: line-through; }
    .tick { width: 16px; height: 16px; border-radius: 50%; border: 1.5px solid var(--border-hover); display: grid; place-items: center; flex: none; }
    .done .tick { background: var(--success); border-color: var(--success); color: var(--on-accent); }
    .env { display: flex; gap: 6px; flex-wrap: wrap; padding: 8px 4px 2px; }
  `]
})
export class SidebarComponent {
  protected readonly status = inject(SetupStatusService);
  protected readonly layout = inject(LayoutService);
  private readonly s = computed(() => this.status.summary());

  protected readonly groups: { label: string; items: NavItem[] }[] = [
    {
      label: 'Setup', items: [
        { label: 'Project Master', link: '/projects', icon: 'layers', count: () => this.s()?.projects || null },
        { label: 'Teams & Leads', link: '/teams', icon: 'users', count: () => this.s()?.teams || null },
        { label: 'Modules & BRDs', link: '/modules', icon: 'boxes', count: () => this.s()?.modules || null }
      ]
    },
    { label: 'Operations', items: [{ label: 'Support Tickets', link: '/tickets', icon: 'inbox', count: () => this.s()?.openTickets || null }] },
    { label: 'Connect', items: [{ label: 'HRMS API & Kit', link: '/integration', icon: 'plug' }] }
  ];
}
