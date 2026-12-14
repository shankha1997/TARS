import { TestBed } from '@angular/core/testing';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { ConfirmDialogComponent } from './confirm-dialog.component';

describe('ConfirmDialogComponent', () => {
  it('should create and display pending confirmation prompt', () => {
    TestBed.configureTestingModule({ imports: [ConfirmDialogComponent] });
    const confirm = TestBed.inject(ConfirmService);
    const fixture = TestBed.createComponent(ConfirmDialogComponent);
    void confirm.ask({ title: 'Delete item?', message: 'This cannot be undone.', danger: true });
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Delete item?');
    expect(fixture.nativeElement.textContent).toContain('This cannot be undone.');
    confirm.answer(false);
  });
});
