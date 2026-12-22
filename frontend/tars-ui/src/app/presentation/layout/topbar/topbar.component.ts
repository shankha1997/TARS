import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LayoutService } from '../../../core/services/layout.service';
import { PageService } from '../../../core/services/page.service';
import { SetupStatusService } from '../../../core/services/setup-status.service';
import { ThemeService } from '../../../core/services/theme.service';
import { IconComponent } from '../../shared/components/icon/icon.component';

@Component({
  selector: 'app-topbar',
  imports: [RouterLink, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './topbar.component.html',
  styleUrl: './topbar.component.scss'
})
export class TopbarComponent {
  protected readonly page = inject(PageService);
  protected readonly status = inject(SetupStatusService);
  protected readonly layout = inject(LayoutService);
  protected readonly theme = inject(ThemeService);
}
