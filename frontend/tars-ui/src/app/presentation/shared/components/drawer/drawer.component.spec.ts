import { TestBed } from '@angular/core/testing';
import { DrawerComponent } from './drawer.component';

describe('DrawerComponent', () => {
  it('should create and show title when open', () => {
    TestBed.configureTestingModule({ imports: [DrawerComponent] });
    const fixture = TestBed.createComponent(DrawerComponent);
    fixture.componentRef.setInput('open', true);
    fixture.componentRef.setInput('title', 'Project Settings');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.querySelector('aside.drawer.open')).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Project Settings');
  });
});
