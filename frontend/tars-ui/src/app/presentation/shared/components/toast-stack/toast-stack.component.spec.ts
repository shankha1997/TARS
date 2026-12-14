import { TestBed } from '@angular/core/testing';
import { ToastService } from '../../../../core/services/toast.service';
import { ToastStackComponent } from './toast-stack.component';

describe('ToastStackComponent', () => {
  it('should create and render active toasts', () => {
    TestBed.configureTestingModule({ imports: [ToastStackComponent] });
    const toast = TestBed.inject(ToastService);
    const fixture = TestBed.createComponent(ToastStackComponent);
    toast.success('Saved', 'Configuration updated');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Saved');
    expect(fixture.nativeElement.textContent).toContain('Configuration updated');
  });
});
