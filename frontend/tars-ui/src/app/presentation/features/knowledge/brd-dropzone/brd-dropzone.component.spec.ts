import { TestBed } from '@angular/core/testing';
import { BrdDropzoneComponent } from './brd-dropzone.component';

describe('BrdDropzoneComponent', () => {
  it('should create and render upload dropzone for target project', () => {
    TestBed.configureTestingModule({ imports: [BrdDropzoneComponent] });
    const fixture = TestBed.createComponent(BrdDropzoneComponent);
    fixture.componentRef.setInput('label', 'HRMS');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Drop SOP, BRD, PRD or Guide files here');
  });
});
