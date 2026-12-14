export interface ProjectDocument {
  fileName: string | null;
  chunkCount: number;
  imageCount: number;
  pageCount: number | null;
  ocrPages: number | null;
  embeddingMode: 'gemini' | 'mock' | string | null;
  uploadedAt: string | null;
  hasFile: boolean;
}

export interface Chunk {
  chunkId: number;
  chunkIndex: number;
  sectionTitle: string | null;
  chunkText: string;
  wordCount: number;
  startPage: number | null;
  endPage: number | null;
  documentName: string | null;
  imageCount: number;
}

export interface ModuleImage {
  imageId: number;
  documentName: string;
  pageNumber: number;
  figureOrder: number;
  sectionTitle: string | null;
  caption: string | null;
  width: number;
  height: number;
  url: string;
}

export interface BrdUploadResult {
  moduleId: number;
  fileName: string;
  chunkCount: number;
  embeddingMode: string;
  uploadedAt: string;
  pageCount: number;
  ocrPages: number;
  skippedPages: number;
  warnings: string[];
  imagesExtracted: number;
}

export interface BatchUploadError {
  fileName: string;
  error: string;
}

export interface BatchBrdUploadResult {
  totalFiles: number;
  uploadedCount: number;
  failedCount: number;
  totalChunks: number;
  totalImages: number;
  results: BrdUploadResult[];
  errors: BatchUploadError[];
}

export interface ReindexDocumentsResult {
  reindexedDocuments: number;
  totalChunks: number;
  totalImages: number;
  warnings: string[];
}

export interface BrdUpload {
  uploadId: number;
  moduleId: number;
  moduleName: string;
  fileName: string;
  fileSizeBytes: number | null;
  status: 'Indexed' | 'Failed' | string;
  error: string | null;
  pageCount: number | null;
  ocrPages: number | null;
  skippedPages: number | null;
  chunkCount: number | null;
  embeddingMode: string | null;
  warnings: string[];
  uploadedAt: string;
  isCurrent: boolean;
  isReplaced: boolean;
}
