import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { LayoutService } from '../../../core/services/layout.service';
import { SetupStatusService } from '../../../core/services/setup-status.service';
import { AiOnboardingComponent } from '../../shared/components/ai-onboarding-banner/ai-onboarding-banner.component';
import { ModalComponent } from '../../shared/components/modal/modal.component';
import { CommandPaletteComponent } from '../command-palette/command-palette.component';
import { SidebarComponent } from '../sidebar/sidebar.component';
import { TopbarComponent } from '../topbar/topbar.component';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, SidebarComponent, CommandPaletteComponent, TopbarComponent, AiOnboardingComponent, ModalComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'layout.closeNav()' },
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss'
})
export class ShellComponent {
  protected readonly layout = inject(LayoutService);
  protected readonly status = inject(SetupStatusService);
  private readonly scroller = viewChild.required<ElementRef<HTMLElement>>('scroller');

  constructor() {
    void this.status.refresh();
    const timer = setInterval(() => void this.status.refresh(), 15000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));

    let lastPath = '';
    inject(Router)
      .events.pipe(
        filter((e): e is NavigationEnd => e instanceof NavigationEnd),
        takeUntilDestroyed()
      )
      .subscribe(e => {
        const path = e.urlAfterRedirects.split('?')[0];
        if (path !== lastPath) this.scroller().nativeElement.scrollTo({ top: 0 });
        lastPath = path;
      });
  }
}
