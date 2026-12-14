import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BrdUploadHistoryComponent } from './brd-upload-history.component';

describe('BrdUploadHistoryComponent', () => {
  it('should create and render Upload Audit History title', () => {
    TestBed.configureTestingModule({
      imports: [BrdUploadHistoryComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    const fixture = TestBed.createComponent(BrdUploadHistoryComponent);
    fixture.componentRef.setInput('projectId', 1);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Upload Audit History');
  });
});
