import { Injectable, inject } from '@angular/core';
import {
  BatchBrdUploadResult,
  BrdUpload,
  BrdUploadResult,
  Chunk,
  ModuleImage,
  ProjectDocument,
  ReindexDocumentsResult
} from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class DocumentsApiService {
  private readonly client = inject(ApiClientService);

  documents(projectId: number): Promise<ProjectDocument[]> {
    return this.client.get<ProjectDocument[]>(`/projects/${projectId}/documents`);
  }

  uploadDocument(projectId: number, file: File): Promise<BrdUploadResult> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.client.post<BrdUploadResult>(`/projects/${projectId}/documents`, form);
  }

  uploadDocumentsBatch(
    projectId: number,
    files: File[],
    onProgress?: (percent: number) => void
  ): Promise<BatchBrdUploadResult> {
    const form = new FormData();
    for (const file of files) form.append('files', file, file.name);
    return this.client.postMultipartWithProgress<BatchBrdUploadResult>(
      `/projects/${projectId}/documents/batch`,
      form,
      onProgress
    );
  }

  removeDocument(projectId: number, fileName: string): Promise<void> {
    return this.client.del(`/projects/${projectId}/documents?fileName=${encodeURIComponent(fileName)}`);
  }

  reindexProjectDocuments(projectId: number, fileName?: string | null): Promise<ReindexDocumentsResult> {
    const qs = fileName ? `?fileName=${encodeURIComponent(fileName)}` : '';
    return this.client.post<ReindexDocumentsResult>(`/projects/${projectId}/reindex-documents${qs}`, {});
  }

  projectChunks(projectId: number, documentName?: string | null): Promise<Chunk[]> {
    const qs = documentName ? `?documentName=${encodeURIComponent(documentName)}` : '';
    return this.client.get<Chunk[]>(`/projects/${projectId}/chunks${qs}`);
  }

  projectImages(projectId: number, documentName?: string | null): Promise<ModuleImage[]> {
    const qs = documentName ? `?documentName=${encodeURIComponent(documentName)}` : '';
    return this.client.get<ModuleImage[]>(`/projects/${projectId}/images${qs}`);
  }

  brdUploads(projectId: number): Promise<BrdUpload[]> {
    return this.client.get<BrdUpload[]>(`/projects/${projectId}/uploads`);
  }
}
