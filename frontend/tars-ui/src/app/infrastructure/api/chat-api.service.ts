import { Injectable, inject } from '@angular/core';
import {
  ChatImage,
  ChatRequest,
  ChatResponse,
  ChatSessionDetail,
  ChatSessionPage,
  ChatSource,
  Narration
} from '../../domain/models';
import { ApiClientService } from './api-client.service';

export interface ChatStreamHandlers {
  onStatus?: (phase: string) => void;
  onDelta?: (text: string) => void;
  onStep?: (index: number, text: string) => void;
  onImages?: (images: ChatImage[]) => void;
  onSources?: (sources: ChatSource[]) => void;
  onReset?: () => void;
  /** The full answer. With voice on, the stream stays open after this until the audio arrives. */
  onDone?: (answer: ChatResponse) => void;
  onAudio?: (narration: Narration) => void;
  onAudioError?: (message: string) => void;
}

@Injectable({ providedIn: 'root' })
export class ChatApiService {
  private readonly client = inject(ApiClientService);

  chatHistory(
    opts: { projectId?: number | null; search?: string; source?: string; page?: number; pageSize?: number } = {}
  ): Promise<ChatSessionPage> {
    const qs = new URLSearchParams();
    if (opts.projectId) qs.set('projectId', String(opts.projectId));
    if (opts.search?.trim()) qs.set('search', opts.search.trim());
    if (opts.source?.trim()) qs.set('source', opts.source.trim());
    if (opts.page) qs.set('page', String(opts.page));
    if (opts.pageSize) qs.set('pageSize', String(opts.pageSize));
    const q = qs.toString();
    return this.client.get<ChatSessionPage>(`/chat-history${q ? `?${q}` : ''}`);
  }

  chatSession(sessionId: string): Promise<ChatSessionDetail> {
    return this.client.get<ChatSessionDetail>(`/chat-history/${encodeURIComponent(sessionId)}`);
  }

  narrate(sessionId: string, messageId: number): Promise<Narration> {
    return this.client.post<Narration>('/chat/narration', { sessionId, messageId });
  }

  renameChatSession(sessionId: string, title: string): Promise<void> {
    return this.client.patch<void>(`/chat-history/${encodeURIComponent(sessionId)}`, { title });
  }

  deleteChatSession(sessionId: string): Promise<void> {
    return this.client.del(`/chat-history/${encodeURIComponent(sessionId)}`);
  }

  clearChatHistory(projectId?: number | null): Promise<{ deleted: number }> {
    return this.client.del<{ deleted: number }>(projectId ? `/chat-history?projectId=${projectId}` : '/chat-history');
  }

  chatStreamEndpoint(projectCode: string): string {
    return this.client.url(`/v1/projects/${encodeURIComponent(projectCode)}/chat/stream`);
  }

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
        const errJson = (await res.json()) as { error?: string; title?: string };
        if (errJson?.error) msg = errJson.error;
        else if (errJson?.title) msg = errJson.title;
      } catch {
        /* ignore */
      }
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
          case 'status':
            handlers.onStatus?.(String(payload['phase'] ?? ''));
            break;
          case 'delta':
            handlers.onDelta?.(String(payload['text'] ?? ''));
            break;
          case 'step':
            handlers.onStep?.(Number(payload['index'] ?? 0), String(payload['text'] ?? ''));
            break;
          case 'images':
            handlers.onImages?.((payload['images'] as ChatImage[]) ?? []);
            break;
          case 'sources':
            handlers.onSources?.((payload['sources'] as ChatSource[]) ?? []);
            break;
          case 'reset':
            handlers.onReset?.();
            break;
          case 'done':
            finalDone = payload as unknown as ChatResponse;
            handlers.onDone?.(finalDone);
            break;
          case 'audio':
            handlers.onAudio?.(payload as unknown as Narration);
            break;
          case 'audio_error':
            handlers.onAudioError?.(String(payload['error'] ?? 'Voice is unavailable.'));
            break;
          case 'error':
            throw new Error(String(payload['error'] ?? 'Stream failed'));
        }
      }
    }

    if (!finalDone) throw new Error('Stream ended without a final response.');
    return finalDone;
  }
}
