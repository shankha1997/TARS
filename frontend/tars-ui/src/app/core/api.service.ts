import { HttpClient, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from './config';
import {
  AiKeyValidationResult, AiSettings, AiSettingsUpdate, BatchBrdUploadResult, BrdUpload, BrdUploadResult, ChatImage,
  ChatRequest, ChatResponse, ChatSessionDetail, ChatSessionPage, ChatSource, Chunk, DashboardSummary,
  ModuleImage, Project, ProjectApiKey, ProjectCreated, ProjectDocument, ProjectUpsert,
  ReindexDocumentsResult, UsageSummary, VectorSettings, VectorSettingsUpdate, VectorSyncResult,
  VectorTokenValidate, VectorVerifyResult
} from './models';

export interface ChatStreamHandlers {
  onStatus?: (phase: string) => void;
  onDelta?: (text: string) => void;
  onStep?: (index: number, text: string) => void;
  onImages?: (images: ChatImage[]) => void;
  onSources?: (sources: ChatSource[]) => void;
  onReset?: () => void;
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  readonly base = API_BASE_URL;

  private url(path: string): string { return `${this.base}/api${path}`; }
  private get<T>(path: string) { return firstValueFrom(this.http.get<T>(this.url(path))); }
  private post<T>(path: string, body: unknown) { return firstValueFrom(this.http.post<T>(this.url(path), body)); }
  private put<T>(path: string, body: unknown) { return firstValueFrom(this.http.put<T>(this.url(path), body)); }
  private patch<T>(path: string, body: unknown) { return firstValueFrom(this.http.patch<T>(this.url(path), body)); }
  private del<T = void>(path: string) { return firstValueFrom(this.http.delete<T>(this.url(path))); }

  // Dashboard
  summary() { return this.get<DashboardSummary>('/dashboard/summary'); }

  // AI Settings & Usage
  aiSettings() { return this.get<AiSettings>('/settings/ai'); }
  saveAiSettings(body: AiSettingsUpdate) { return this.put<AiSettings>('/settings/ai', body); }
  validateAiKey(apiKey?: string | null) { return this.post<AiKeyValidationResult>('/settings/ai/validate', { apiKey: apiKey ?? null }); }
  usageSummary(projectId?: number | null, days = 7) {
    const qs = new URLSearchParams({ days: String(days) });
    if (projectId) qs.set('projectId', String(projectId));
    return this.get<UsageSummary>(`/usage/summary?${qs.toString()}`);
  }

  // Projects & Keys
  projects() { return this.get<Project[]>('/projects'); }
  createProject(body: ProjectUpsert) { return this.post<ProjectCreated>('/projects', body); }
  updateProject(id: number, body: ProjectUpsert) { return this.put<Project>(`/projects/${id}`, body); }
  deleteProject(id: number) { return this.del(`/projects/${id}`); }
  projectApiKey(id: number) { return this.get<ProjectApiKey>(`/projects/${id}/api-key`); }
  rotateProjectApiKey(id: number) { return this.post<ProjectApiKey>(`/projects/${id}/rotate-api-key`, {}); }
  vectorSettings() { return this.get<VectorSettings>('/vector/settings'); }
  saveVectorSettings(body: VectorSettingsUpdate) { return this.put<VectorSettings>('/vector/settings', body); }
  validateVectorSettings(body?: VectorTokenValidate | null) { return this.post<VectorVerifyResult>('/vector/settings/validate', body ?? {}); }
  verifyVectorConnection() { return this.get<VectorVerifyResult>('/vector/verify'); }
  syncProjectVectors(id: number) { return this.post<VectorSyncResult>(`/projects/${id}/vector/sync`, {}); }
  reindexProjectDocuments(id: number, fileName?: string | null) {
    const qs = fileName ? `?fileName=${encodeURIComponent(fileName)}` : '';
    return this.post<ReindexDocumentsResult>(`/projects/${id}/reindex-documents${qs}`, {});
  }

  // Project Documents (module-independent)
  documents(projectId: number) { return this.get<ProjectDocument[]>(`/projects/${projectId}/documents`); }
  uploadDocument(projectId: number, file: File) {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.post<BrdUploadResult>(`/projects/${projectId}/documents`, form);
  }
  async uploadDocumentsBatch(
    projectId: number,
    files: File[],
    onProgress?: (percent: number) => void
  ): Promise<BatchBrdUploadResult> {
    const form = new FormData();
    for (const file of files) form.append('files', file, file.name);
    return await new Promise<BatchBrdUploadResult>((resolve, reject) => {
      this.http.post<BatchBrdUploadResult>(this.url(`/projects/${projectId}/documents/batch`), form, {
        reportProgress: true,
        observe: 'events'
      }).subscribe({
        next: ev => {
          if (ev.type === HttpEventType.UploadProgress && ev.total) {
            onProgress?.(Math.min(100, Math.round((ev.loaded / ev.total) * 100)));
          } else if (ev.type === HttpEventType.Response && ev.body) {
            resolve(ev.body);
          }
        },
        error: err => reject(err)
      });
    });
  }
  removeDocument(projectId: number, fileName: string) {
    return this.del(`/projects/${projectId}/documents?fileName=${encodeURIComponent(fileName)}`);
  }
  projectChunks(projectId: number, documentName?: string | null) {
    const qs = documentName ? `?documentName=${encodeURIComponent(documentName)}` : '';
    return this.get<Chunk[]>(`/projects/${projectId}/chunks${qs}`);
  }
  projectImages(projectId: number, documentName?: string | null) {
    const qs = documentName ? `?documentName=${encodeURIComponent(documentName)}` : '';
    return this.get<ModuleImage[]>(`/projects/${projectId}/images${qs}`);
  }
  syncAllVectors() { return this.post<VectorSyncResult>('/vector/sync', {}); }

  brdUploads(projectId: number) {
    return this.get<BrdUpload[]>(`/projects/${projectId}/uploads`);
  }

  // Chat History
  chatHistory(opts: { projectId?: number | null; search?: string; source?: string; page?: number; pageSize?: number } = {}) {
    const qs = new URLSearchParams();
    if (opts.projectId) qs.set('projectId', String(opts.projectId));
    if (opts.search?.trim()) qs.set('search', opts.search.trim());
    if (opts.source?.trim()) qs.set('source', opts.source.trim());
    if (opts.page) qs.set('page', String(opts.page));
    if (opts.pageSize) qs.set('pageSize', String(opts.pageSize));
    const q = qs.toString();
    return this.get<ChatSessionPage>(`/chat-history${q ? `?${q}` : ''}`);
  }
  chatSession(sessionId: string) { return this.get<ChatSessionDetail>(`/chat-history/${encodeURIComponent(sessionId)}`); }
  renameChatSession(sessionId: string, title: string) { return this.patch<void>(`/chat-history/${encodeURIComponent(sessionId)}`, { title }); }
  deleteChatSession(sessionId: string) { return this.del(`/chat-history/${encodeURIComponent(sessionId)}`); }
  clearChatHistory(projectId?: number | null) {
    return this.del<{ deleted: number }>(projectId ? `/chat-history?projectId=${projectId}` : '/chat-history');
  }

  // Public Project Chatbot Endpoints
  chatEndpoint(projectCode: string) { return this.url(`/v1/projects/${encodeURIComponent(projectCode)}/chat`); }
  chatStreamEndpoint(projectCode: string) { return this.url(`/v1/projects/${encodeURIComponent(projectCode)}/chat/stream`); }
  healthEndpoint(projectCode: string) { return this.url(`/v1/projects/${encodeURIComponent(projectCode)}/health`); }

  async chatStream(
    projectCode: string,
    body: ChatRequest,
    handlers: ChatStreamHandlers = {},
    signal?: AbortSignal
  ): Promise<ChatResponse> {
    const res = await fetch(this.chatStreamEndpoint(projectCode), {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-Tars-Playground': '1'
      },
      body: JSON.stringify(body),
      signal
    });

    const contentType = res.headers.get('content-type') || '';
    if (!res.ok || !contentType.includes('text/event-stream')) {
      let msg = `Chat request failed (HTTP ${res.status})`;
      try {
        const errJson = await res.json() as { error?: string; title?: string };
        if (errJson?.error) msg = errJson.error;
        else if (errJson?.title) msg = errJson.title;
      } catch { /* ignore */ }
      throw new Error(msg);
    }

    const reader = res.body?.getReader();
    if (!reader) throw new Error('Streaming response body unavailable.');
    const decoder = new TextDecoder();
    let buffer = '';
    let finalDone: ChatResponse | null = null;

    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });

      while (true) {
        const sep = buffer.indexOf('\n\n');
        if (sep < 0) break;
        const block = buffer.slice(0, sep);
        buffer = buffer.slice(sep + 2);

        let eventType = 'message';
        const dataLines: string[] = [];
        for (const rawLine of block.split('\n')) {
          const line = rawLine.replace(/\r$/, '');
          if (line.startsWith('event:')) eventType = line.slice(6).trim();
          else if (line.startsWith('data:')) dataLines.push(line.slice(5).trim());
        }
        if (dataLines.length === 0) continue;
        const payload = JSON.parse(dataLines.join('\n')) as Record<string, unknown>;

        switch (eventType) {
          case 'status': handlers.onStatus?.(String(payload['phase'] ?? '')); break;
          case 'delta': handlers.onDelta?.(String(payload['text'] ?? '')); break;
          case 'step': handlers.onStep?.(Number(payload['index'] ?? 0), String(payload['text'] ?? '')); break;
          case 'images': handlers.onImages?.((payload['images'] as ChatImage[]) ?? []); break;
          case 'sources': handlers.onSources?.((payload['sources'] as ChatSource[]) ?? []); break;
          case 'reset': handlers.onReset?.(); break;
          case 'done': finalDone = payload as unknown as ChatResponse; break;
          case 'error': throw new Error(String(payload['error'] ?? 'Stream failed'));
        }
      }
    }

    if (!finalDone) throw new Error('Stream ended without a final response.');
    return finalDone;
  }
}
