import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { httpErrorInterceptor } from '../../../../core/interceptors/http-error.interceptor';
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

  it('offers a new key when the saved one cannot be decrypted on this install', async () => {
    TestBed.configureTestingModule({
      imports: [ProjectsPageComponent],
      providers: [provideHttpClient(withInterceptors([httpErrorInterceptor])), provideHttpClientTesting(), provideRouter([])]
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ProjectsPageComponent);
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/api/projects')).flush([
      { projectId: 1, projectCode: 'hrms', projectName: 'HRMS', projectApiKeyPrefix: 'tars_pk_x', defaultAnalysisMode: 'Balanced', strictnessThreshold: 0.55, isActive: true, updatedAt: new Date().toISOString() }
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const button = (text: string) =>
      Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes(text)) as HTMLButtonElement;
    button('API & Key').click();
    fixture.detectChanges();
    button('Copy Key').click();
    http.expectOne(r => r.url.endsWith('/api/projects/1/api-key')).flush({ error: 'cannot be decrypted' }, { status: 409, statusText: 'Conflict' });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(button('Create new key')).toBeTruthy();
    });
    expect(button('Copy Key').disabled).toBe(true);
  });
});
