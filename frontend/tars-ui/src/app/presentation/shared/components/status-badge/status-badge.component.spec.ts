import { TestBed } from '@angular/core/testing';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
  it('should create and display default active state', () => {
    TestBed.configureTestingModule({ imports: [StatusBadgeComponent] });
    const fixture = TestBed.createComponent(StatusBadgeComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Active');
  });

  it('should render custom label and tone', () => {
    TestBed.configureTestingModule({ imports: [StatusBadgeComponent] });
    const fixture = TestBed.createComponent(StatusBadgeComponent);
    fixture.componentRef.setInput('label', 'Synced');
    fixture.componentRef.setInput('tone', 'accent');
    fixture.detectChanges();

    const pill = fixture.nativeElement.querySelector('.pill.accent');
    expect(pill).toBeTruthy();
    expect(pill?.textContent).toContain('Synced');
  });
});
