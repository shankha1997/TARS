import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ProjectsPageComponent } from './projects-page.component';

describe('ProjectsPageComponent', () => {
  it('should create and render Projects & Chatbot APIs header', () => {
    TestBed.configureTestingModule({
      imports: [ProjectsPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const fixture = TestBed.createComponent(ProjectsPageComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Projects');
  });

  it('should render project endpoint cards with route preview and spec tiles', async () => {
    TestBed.configureTestingModule({
      imports: [ProjectsPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ProjectsPageComponent);
    fixture.detectChanges();

    const req = http.expectOne(r => r.url.endsWith('/api/projects'));
    req.flush([
      {
        projectId: 1,
        projectCode: 'hrms',
        projectName: 'HRMS',
        description: 'HRMS SOPs and workflows',
        projectApiKeyPrefix: 'tars_pk_wQ7ZC9K',
        defaultModel: null,
        defaultAnalysisMode: 'Balanced',
        strictnessThreshold: 0.55,
        includeVisualExamples: true,
        isActive: true,
        documentCount: 25,
        imageCount: 169,
        chatSessionCount: 3,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString()
      }
    ]);

    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.proj-card')).toBeTruthy();
    expect(el.textContent).toContain('/api/v1/projects/hrms/chat');
    expect(el.textContent).toContain('25 documents');
    expect(el.textContent).toContain('Open Chat');
  });
});
