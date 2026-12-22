import { Injectable, inject } from '@angular/core';
import {
  AiKeyValidationResult,
  AiSettings,
  AiSettingsUpdate,
  Analytics,
  AnalyticsDays,
  BatchBrdUploadResult,
  BrdUpload,
  BrdUploadResult,
  ChatRequest,
  ChatResponse,
  ChatSessionDetail,
  ChatSessionPage,
  Chunk,
  DashboardSummary,
  ModuleImage,
  Project,
  ProjectApiKey,
  ProjectCreated,
  ProjectDocument,
  ProjectUpsert,
  ReindexDocumentsResult,
  SupabaseCheckResult,
  SupabaseConnect,
  SupabaseSettings,
  UsageSummary,
  VectorSettings,
  VectorSyncResult,
  VectorVerifyResult,
  Narration,
  VoiceKeyValidationResult,
  VoiceSettings,
  VoiceSettingsUpdate
} from '../../domain/models';
import { AnalyticsApiService } from './analytics-api.service';
import { ApiClientService } from './api-client.service';
import { ChatApiService, ChatStreamHandlers } from './chat-api.service';
import { DashboardApiService } from './dashboard-api.service';
import { DocumentsApiService } from './documents-api.service';
import { ProjectsApiService } from './projects-api.service';
import { SettingsApiService } from './settings-api.service';
import { UsageApiService } from './usage-api.service';
import { VectorApiService } from './vector-api.service';

export type { ChatStreamHandlers };

/** Unified API facade delegating to feature-scoped infrastructure repositories. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly client = inject(ApiClientService);
  private readonly dashboardApi = inject(DashboardApiService);
  private readonly settingsApi = inject(SettingsApiService);
  private readonly usageApi = inject(UsageApiService);
  private readonly analyticsApi = inject(AnalyticsApiService);
  private readonly projectsApi = inject(ProjectsApiService);
  private readonly vectorApi = inject(VectorApiService);
  private readonly documentsApi = inject(DocumentsApiService);
  private readonly chatApi = inject(ChatApiService);

  get base(): string {
    return this.client.base;
  }

  // Dashboard
  summary(): Promise<DashboardSummary> {
    return this.dashboardApi.summary();
  }

  // AI Settings & Usage
  aiSettings(): Promise<AiSettings> {
    return this.settingsApi.aiSettings();
  }
  saveAiSettings(body: AiSettingsUpdate): Promise<AiSettings> {
    return this.settingsApi.saveAiSettings(body);
  }
  validateAiKey(apiKey?: string | null): Promise<AiKeyValidationResult> {
    return this.settingsApi.validateAiKey(apiKey);
  }
  voiceSettings(): Promise<VoiceSettings> {
    return this.settingsApi.voiceSettings();
  }
  saveVoiceSettings(body: VoiceSettingsUpdate): Promise<VoiceSettings> {
    return this.settingsApi.saveVoiceSettings(body);
  }
  validateVoiceKey(apiKey?: string | null): Promise<VoiceKeyValidationResult> {
    return this.settingsApi.validateVoiceKey(apiKey);
  }
  supabaseSettings(): Promise<SupabaseSettings> {
    return this.settingsApi.supabaseSettings();
  }
  connectSupabase(body: SupabaseConnect): Promise<SupabaseCheckResult> {
    return this.settingsApi.connectSupabase(body);
  }
  validateSupabase(): Promise<SupabaseCheckResult> {
    return this.settingsApi.validateSupabase();
  }
  disconnectSupabase(): Promise<SupabaseSettings> {
    return this.settingsApi.disconnectSupabase();
  }
  usageSummary(projectId?: number | null, days = 7): Promise<UsageSummary> {
    return this.usageApi.usageSummary(projectId, days);
  }

  // Analytics
  analytics(days: AnalyticsDays, projectId?: number | null): Promise<Analytics> {
    return this.analyticsApi.analytics(days, projectId);
  }

  // Projects & Keys
  projects(): Promise<Project[]> {
    return this.projectsApi.projects();
  }
  createProject(body: ProjectUpsert): Promise<ProjectCreated> {
    return this.projectsApi.createProject(body);
  }
  updateProject(id: number, body: ProjectUpsert): Promise<Project> {
    return this.projectsApi.updateProject(id, body);
  }
  deleteProject(id: number): Promise<void> {
    return this.projectsApi.deleteProject(id);
  }
  projectApiKey(id: number): Promise<ProjectApiKey> {
    return this.projectsApi.projectApiKey(id);
  }
  rotateProjectApiKey(id: number): Promise<ProjectApiKey> {
    return this.projectsApi.rotateProjectApiKey(id);
  }

  // Vector Store
  vectorSettings(): Promise<VectorSettings> {
    return this.vectorApi.vectorSettings();
  }
  verifyVectorConnection(): Promise<VectorVerifyResult> {
    return this.vectorApi.verifyVectorConnection();
  }
  syncProjectVectors(id: number): Promise<VectorSyncResult> {
    return this.vectorApi.syncProjectVectors(id);
  }
  syncAllVectors(): Promise<VectorSyncResult> {
    return this.vectorApi.syncAllVectors();
  }

  // Project Documents
  reindexProjectDocuments(id: number, fileName?: string | null): Promise<ReindexDocumentsResult> {
    return this.documentsApi.reindexProjectDocuments(id, fileName);
  }
  documents(projectId: number): Promise<ProjectDocument[]> {
    return this.documentsApi.documents(projectId);
  }
  uploadDocument(projectId: number, file: File): Promise<BrdUploadResult> {
    return this.documentsApi.uploadDocument(projectId, file);
  }
  uploadDocumentsBatch(
    projectId: number,
    files: File[],
    onProgress?: (percent: number) => void
  ): Promise<BatchBrdUploadResult> {
    return this.documentsApi.uploadDocumentsBatch(projectId, files, onProgress);
  }
  removeDocument(projectId: number, fileName: string): Promise<void> {
    return this.documentsApi.removeDocument(projectId, fileName);
  }
  projectChunks(projectId: number, documentName?: string | null): Promise<Chunk[]> {
    return this.documentsApi.projectChunks(projectId, documentName);
  }
  projectImages(projectId: number, documentName?: string | null): Promise<ModuleImage[]> {
    return this.documentsApi.projectImages(projectId, documentName);
  }
  brdUploads(projectId: number): Promise<BrdUpload[]> {
    return this.documentsApi.brdUploads(projectId);
  }

  // Chat History & Endpoints
  chatHistory(
    opts: { projectId?: number | null; search?: string; source?: string; page?: number; pageSize?: number } = {}
  ): Promise<ChatSessionPage> {
    return this.chatApi.chatHistory(opts);
  }
  chatSession(sessionId: string): Promise<ChatSessionDetail> {
    return this.chatApi.chatSession(sessionId);
  }
  narrate(sessionId: string, messageId: number): Promise<Narration> {
    return this.chatApi.narrate(sessionId, messageId);
  }
  renameChatSession(sessionId: string, title: string): Promise<void> {
    return this.chatApi.renameChatSession(sessionId, title);
  }
  deleteChatSession(sessionId: string): Promise<void> {
    return this.chatApi.deleteChatSession(sessionId);
  }
  clearChatHistory(projectId?: number | null): Promise<{ deleted: number }> {
    return this.chatApi.clearChatHistory(projectId);
  }
  chatStreamEndpoint(projectCode: string): string {
    return this.chatApi.chatStreamEndpoint(projectCode);
  }
  chatStream(
    projectCode: string,
    body: ChatRequest,
    handlers: ChatStreamHandlers = {},
    signal?: AbortSignal
  ): Promise<ChatResponse> {
    return this.chatApi.chatStream(projectCode, body, handlers, signal);
  }
}
