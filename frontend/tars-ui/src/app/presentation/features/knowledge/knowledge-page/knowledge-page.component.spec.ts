import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { KnowledgePageComponent } from './knowledge-page.component';

describe('KnowledgePageComponent', () => {
  it('should create and render Knowledge Base heading', () => {
    TestBed.configureTestingModule({
      imports: [KnowledgePageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(KnowledgePageComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Knowledge Base');
  });
});
