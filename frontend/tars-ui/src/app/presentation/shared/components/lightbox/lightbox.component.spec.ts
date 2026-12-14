import { TestBed } from '@angular/core/testing';
import { LightboxComponent } from './lightbox.component';

describe('LightboxComponent', () => {
  it('should create and show image when src is provided', () => {
    TestBed.configureTestingModule({ imports: [LightboxComponent] });
    const fixture = TestBed.createComponent(LightboxComponent);
    fixture.componentRef.setInput('src', 'https://example.com/diagram.png');
    fixture.componentRef.setInput('caption', 'Figure 1');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    const img = fixture.nativeElement.querySelector('img') as HTMLImageElement | null;
    expect(img).toBeTruthy();
    expect(img?.alt).toBe('Figure 1');
  });
});
