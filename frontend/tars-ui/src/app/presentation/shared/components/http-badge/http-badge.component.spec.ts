import { TestBed } from '@angular/core/testing';
import { HttpBadgeComponent } from './http-badge.component';

describe('HttpBadgeComponent', () => {
  it('should create and hide badge when status is null', () => {
    TestBed.configureTestingModule({ imports: [HttpBadgeComponent] });
    const fixture = TestBed.createComponent(HttpBadgeComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.querySelector('.pill')).toBeNull();
  });

  it('should render success tone for HTTP 200', () => {
    TestBed.configureTestingModule({ imports: [HttpBadgeComponent] });
    const fixture = TestBed.createComponent(HttpBadgeComponent);
    fixture.componentRef.setInput('status', 200);
    fixture.detectChanges();

    const pill = fixture.nativeElement.querySelector('.pill.success');
    expect(pill).toBeTruthy();
    expect(pill?.textContent).toContain('HTTP 200');
  });
});
