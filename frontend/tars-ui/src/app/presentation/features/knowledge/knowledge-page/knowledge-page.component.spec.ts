import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConfirmService } from '../../../../core/services/confirm.service';
import { ApiService } from '../../../../infrastructure/api/api.service';
import { SetupStatusService } from '../../../../core/services/setup-status.service';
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

  it('selects all documents and bulk-deletes each one', async () => {
    const removeDocument = vi.fn().mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      imports: [KnowledgePageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    TestBed.overrideProvider(ApiService, {
      useValue: { projects: vi.fn().mockResolvedValue([]), documents: vi.fn().mockResolvedValue([]), removeDocument }
    });
    TestBed.overrideProvider(ConfirmService, { useValue: { ask: vi.fn().mockResolvedValue(true) } });
    TestBed.overrideProvider(SetupStatusService, { useValue: { refresh: vi.fn().mockResolvedValue(undefined) } });
    const c = TestBed.createComponent(KnowledgePageComponent).componentInstance as any;
    c.selectedId.set(7);
    c.documents.set([
      { fileName: 'a.docx', chunkCount: 1, imageCount: 0 },
      { fileName: 'b.docx', chunkCount: 2, imageCount: 1 }
    ]);

    c.toggleAll();
    expect(c.allPicked()).toBe(true);
    await c.removeSelected();

    expect(removeDocument).toHaveBeenCalledTimes(2);
    expect(removeDocument).toHaveBeenCalledWith(7, 'b.docx');
    expect(c.picked().size).toBe(0);
  });

  it('deletes every document with Delete all, even when none are ticked', async () => {
    const removeDocument = vi.fn().mockResolvedValue(undefined);
    TestBed.configureTestingModule({
      imports: [KnowledgePageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    TestBed.overrideProvider(ApiService, {
      useValue: { projects: vi.fn().mockResolvedValue([]), documents: vi.fn().mockResolvedValue([]), removeDocument }
    });
    TestBed.overrideProvider(ConfirmService, { useValue: { ask: vi.fn().mockResolvedValue(true) } });
    TestBed.overrideProvider(SetupStatusService, { useValue: { refresh: vi.fn().mockResolvedValue(undefined) } });
    const c = TestBed.createComponent(KnowledgePageComponent).componentInstance as any;
    c.selectedId.set(7);
    c.documents.set([
      { fileName: 'a.docx', chunkCount: 1, imageCount: 0 },
      { fileName: 'b.docx', chunkCount: 2, imageCount: 1 }
    ]);

    await c.removeAll();

    expect(removeDocument).toHaveBeenCalledTimes(2);
    expect(removeDocument).toHaveBeenCalledWith(7, 'a.docx');
  });

  it('restores the previous selection when Delete all is cancelled', async () => {
    const removeDocument = vi.fn();
    TestBed.configureTestingModule({
      imports: [KnowledgePageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    TestBed.overrideProvider(ApiService, {
      useValue: { projects: vi.fn().mockResolvedValue([]), documents: vi.fn().mockResolvedValue([]), removeDocument }
    });
    TestBed.overrideProvider(ConfirmService, { useValue: { ask: vi.fn().mockResolvedValue(false) } });
    const c = TestBed.createComponent(KnowledgePageComponent).componentInstance as any;
    c.selectedId.set(7);
    c.documents.set([
      { fileName: 'a.docx', chunkCount: 1, imageCount: 0 },
      { fileName: 'b.docx', chunkCount: 2, imageCount: 1 }
    ]);
    c.togglePick('a.docx');

    await c.removeAll();

    expect(removeDocument).not.toHaveBeenCalled();
    expect([...c.picked()]).toEqual(['a.docx']);
  });
});
