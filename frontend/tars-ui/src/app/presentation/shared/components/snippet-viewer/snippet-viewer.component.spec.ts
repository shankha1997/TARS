import { TestBed } from '@angular/core/testing';
import { SnippetViewerComponent } from './snippet-viewer.component';

describe('SnippetViewerComponent', () => {
  it('should create and display code snippet', () => {
    TestBed.configureTestingModule({ imports: [SnippetViewerComponent] });
    const fixture = TestBed.createComponent(SnippetViewerComponent);
    fixture.componentRef.setInput('label', 'curl');
    fixture.componentRef.setInput('code', 'curl http://localhost:5055/api/projects');
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('curl http://localhost:5055/api/projects');
  });
});
