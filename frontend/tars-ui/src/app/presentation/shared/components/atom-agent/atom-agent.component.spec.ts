import { TestBed } from '@angular/core/testing';
import { AtomAgentComponent } from './atom-agent.component';

describe('AtomAgentComponent', () => {
  it('shows the three services in orbit and moves the mouth only while talking', () => {
    const fixture = TestBed.createComponent(AtomAgentComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('.electron').length).toBe(3);
    expect(el.querySelector('.talking')).toBeNull();

    fixture.componentRef.setInput('talking', true);
    fixture.detectChanges();
    expect(el.querySelector('.talking')).toBeTruthy();
  });
});
