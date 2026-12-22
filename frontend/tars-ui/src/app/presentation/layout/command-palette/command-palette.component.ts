import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { LayoutService } from '../../../core/services/layout.service';
import { ThemeService } from '../../../core/services/theme.service';
import { IconName } from '../../../domain/models';
import { IconComponent } from '../../shared/components/icon/icon.component';

interface PaletteItem {
  label: string;
  hint: string;
  icon: IconName;
  run: () => void;
}

/** Ctrl/⌘ + K quick jump: pages and a few global actions. */
@Component({
  selector: 'app-command-palette',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown)': 'onKey($event)' },
  templateUrl: './command-palette.component.html',
  styleUrl: './command-palette.component.scss'
})
export class CommandPaletteComponent {
  protected readonly layout = inject(LayoutService);
  private readonly router = inject(Router);
  private readonly theme = inject(ThemeService);
  private readonly input = viewChild<ElementRef<HTMLInputElement>>('input');

  protected readonly query = signal('');
  protected readonly cursor = signal(0);

  private readonly items: PaletteItem[] = [
    { label: 'Setup: connect your keys', hint: 'Page', icon: 'key', run: () => this.go('/setup') },
    { label: 'Command Center', hint: 'Page', icon: 'activity', run: () => this.go('/dashboard') },
    { label: 'Analytics', hint: 'Page', icon: 'zap', run: () => this.go('/analytics') },
    { label: 'Projects & API', hint: 'Page', icon: 'layers', run: () => this.go('/projects') },
    { label: 'Knowledge Base', hint: 'Page', icon: 'fileText', run: () => this.go('/knowledge') },
    { label: 'Chat Playground', hint: 'Page', icon: 'messageSquare', run: () => this.go('/playground') },
    { label: 'Chat History', hint: 'Page', icon: 'history', run: () => this.go('/history') },
    { label: 'AI Settings & Usage', hint: 'Page', icon: 'sliders', run: () => this.go('/settings') },
    { label: 'Create a new project', hint: 'Action', icon: 'plus', run: () => this.go('/projects', { new: 1 }) },
    { label: 'Upload documents', hint: 'Action', icon: 'upload', run: () => this.go('/knowledge') },
    { label: 'Toggle light / dark theme', hint: 'Action', icon: 'sun', run: () => this.theme.toggle() }
  ];

  protected readonly results = computed(() => {
    const q = this.query().trim().toLowerCase();
    return q ? this.items.filter(i => i.label.toLowerCase().includes(q)) : this.items;
  });

  constructor() {
    effect(() => {
      if (this.layout.paletteOpen()) {
        this.query.set('');
        this.cursor.set(0);
        queueMicrotask(() => this.input()?.nativeElement.focus());
      }
    });
  }

  protected onKey(e: KeyboardEvent): void {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      if (this.layout.paletteOpen()) this.layout.closePalette();
      else this.layout.openPalette();
      return;
    }
    if (!this.layout.paletteOpen()) return;
    const n = this.results().length;
    if (e.key === 'Escape') {
      this.layout.closePalette();
    } else if (e.key === 'ArrowDown' && n) {
      e.preventDefault();
      this.cursor.update(c => (c + 1) % n);
    } else if (e.key === 'ArrowUp' && n) {
      e.preventDefault();
      this.cursor.update(c => (c - 1 + n) % n);
    } else if (e.key === 'Enter' && n) {
      e.preventDefault();
      this.pick(this.results()[Math.min(this.cursor(), n - 1)]);
    }
  }

  protected setQuery(value: string): void {
    this.query.set(value);
    this.cursor.set(0);
  }

  protected pick(item: PaletteItem): void {
    this.layout.closePalette();
    item.run();
  }

  private go(path: string, queryParams?: Record<string, number>): void {
    this.layout.closeNav();
    void this.router.navigate([path], { queryParams });
  }
}
