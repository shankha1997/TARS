import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { LayoutService } from '../../../core/services/layout.service';
import { CommandPaletteComponent } from './command-palette.component';

describe('CommandPaletteComponent', () => {
  it('opens on Ctrl+K and filters results', () => {
    TestBed.configureTestingModule({ imports: [CommandPaletteComponent], providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(CommandPaletteComponent);
    const layout = TestBed.inject(LayoutService);
    fixture.detectChanges();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'k', ctrlKey: true }));
    fixture.detectChanges();
    expect(layout.paletteOpen()).toBe(true);

    const input: HTMLInputElement = fixture.nativeElement.querySelector('.palette-input');
    input.value = 'analytics';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    const items = fixture.nativeElement.querySelectorAll('.palette-item');
    expect(items.length).toBe(1);
    expect(items[0].textContent).toContain('Analytics');
  });
});
