import { TestBed } from '@angular/core/testing';
import { ClayArtComponent, ClayArtName } from './clay-art.component';

describe('ClayArtComponent', () => {
  it('draws every illustration and hides it from screen readers', () => {
    const fixture = TestBed.createComponent(ClayArtComponent);
    const names: ClayArtName[] = ['gemini', 'database', 'voice', 'stream', 'docs', 'chart', 'history', 'gears'];
    for (const name of names) {
      fixture.componentRef.setInput('name', name);
      fixture.detectChanges();
      const svg = fixture.nativeElement.querySelector('svg') as SVGElement;
      expect(svg.getAttribute('aria-hidden')).toBe('true');
      expect(svg.children.length, name).toBeGreaterThan(1);
    }
  });
});
