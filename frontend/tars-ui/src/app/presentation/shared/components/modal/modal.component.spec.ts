import { TestBed } from '@angular/core/testing';
import { ModalComponent } from './modal.component';

describe('ModalComponent', () => {
  it('should create and toggle open state', () => {
    TestBed.configureTestingModule({ imports: [ModalComponent] });
    const fixture = TestBed.createComponent(ModalComponent);
    fixture.componentRef.setInput('open', true);
    fixture.componentRef.setInput('title', 'Configure');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.querySelector('.modal.open')).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Configure');
  });
});
