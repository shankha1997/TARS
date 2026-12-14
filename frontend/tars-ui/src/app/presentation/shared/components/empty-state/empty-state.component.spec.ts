import { TestBed } from '@angular/core/testing';
import { EmptyStateComponent } from './empty-state.component';

describe('EmptyStateComponent', () => {
  it('should create with title and description', () => {
    TestBed.configureTestingModule({ imports: [EmptyStateComponent] });
    const fixture = TestBed.createComponent(EmptyStateComponent);
    fixture.componentRef.setInput('title', 'No items found');
    fixture.componentRef.setInput('description', 'Upload a document to get started.');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('No items found');
    expect(fixture.nativeElement.textContent).toContain('Upload a document to get started.');
  });

  it('should render TARS brand logo when useBrandLogo is true', () => {
    TestBed.configureTestingModule({ imports: [EmptyStateComponent] });
    const fixture = TestBed.createComponent(EmptyStateComponent);
    fixture.componentRef.setInput('title', 'Ask TARS');
    fixture.componentRef.setInput('useBrandLogo', true);
    fixture.detectChanges();

    const img = fixture.nativeElement.querySelector('img[alt="TARS Studio Logo"]');
    expect(img).toBeTruthy();
  });
});
