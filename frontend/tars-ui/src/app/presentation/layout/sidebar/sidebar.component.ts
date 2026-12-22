import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { LayoutService } from '../../../core/services/layout.service';
import { SetupStatusService } from '../../../core/services/setup-status.service';
import { IconName } from '../../../domain/models';
import { IconComponent } from '../../shared/components/icon/icon.component';

interface NavItem {
  label: string;
  link: string;
  icon: IconName;
  count?: () => number | null;
}

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './sidebar.component.html',
  styleUrl: './sidebar.component.scss'
})
export class SidebarComponent {
  protected readonly status = inject(SetupStatusService);
  protected readonly layout = inject(LayoutService);
  private readonly s = computed(() => this.status.summary());

  protected readonly groups: { label: string; items: NavItem[] }[] = [
    {
      label: 'Workspace',
      items: [
        { label: 'Setup', link: '/setup', icon: 'key' },
        { label: 'Command Center', link: '/dashboard', icon: 'activity' },
        { label: 'Analytics', link: '/analytics', icon: 'zap' },
        { label: 'Projects & API', link: '/projects', icon: 'layers', count: () => this.s()?.projects || null },
        { label: 'Knowledge Base', link: '/knowledge', icon: 'fileText', count: () => this.s()?.documents || null }
      ]
    },
    {
      label: 'Chat Studio',
      items: [
        { label: 'Chat Playground', link: '/playground', icon: 'messageSquare' },
        { label: 'Chat History', link: '/history', icon: 'history', count: () => this.s()?.chatSessions || null }
      ]
    },
    {
      label: 'System',
      items: [{ label: 'AI Settings & Usage', link: '/settings', icon: 'sliders' }]
    }
  ];
}
