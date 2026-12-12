export interface ModelTierLimits {
  rpm: number;
  rpd: number;
  tpm: number;
}

export interface AvailableModel {
  modelId: string;
  displayName: string;
  recommendedMode: AnalysisMode | string;
  tierSummary: string;
  description: string;
  isEmbedding: boolean;
  discoveredLive: boolean;
  effectiveLimits: ModelTierLimits;
}

export interface AnalysisModeInfo {
  mode: AnalysisMode | string;
  label: string;
  defaultModel: string;
  topK: number;
  maxVisuals: number;
  description: string;
}

export type AnalysisMode = 'Fast' | 'Balanced' | 'Deep' | 'StrictVisual';
export type QuotaTier = 'Free' | 'Paid' | 'Custom';

export interface AiSettings {
  provider: string;
  hasApiKey: boolean;
  apiKeyLast4: string | null;
  isValidated: boolean;
  lastValidatedAt: string | null;
  isMock: boolean;
  defaultModel: string;
  defaultAnalysisMode: AnalysisMode | string;
  embeddingModel: string;
  quotaTier: QuotaTier | string;
  modelLimits: Record<string, ModelTierLimits>;
  availableModels: AvailableModel[];
  analysisModes: AnalysisModeInfo[];
}

export interface AiSettingsUpdate {
  apiKey?: string | null;
  clearApiKey?: boolean;
  defaultModel?: string | null;
  defaultAnalysisMode?: string | null;
  embeddingModel?: string | null;
  quotaTier?: string | null;
  modelLimits?: Record<string, ModelTierLimits> | null;
}

export interface AiKeyValidationResult {
  valid: boolean;
  message: string;
  apiKeyLast4: string | null;
  checkedAt: string;
  discoveredModels: string[];
}

export interface Project {
  projectId: number;
  projectCode: string;
  projectName: string;
  description: string | null;
  projectApiKeyPrefix: string;
  defaultModel: string | null;
  defaultAnalysisMode: AnalysisMode | string;
  strictnessThreshold: number;
  includeVisualExamples: boolean;
  isActive: boolean;
  documentCount: number;
  chunkCount: number;
  imageCount: number;
  chatSessionCount: number;
  createdAt: string;
  updatedAt: string;
}

export interface ProjectUpsert {
  projectCode: string;
  projectName: string;
  description: string | null;
  defaultModel: string | null;
  defaultAnalysisMode: string;
  strictnessThreshold: number;
  includeVisualExamples: boolean;
  isActive: boolean;
}

export interface ProjectCreated {
  project: Project;
  apiKey: string;
}

export interface ProjectApiKey {
  projectId: number;
  projectCode: string;
  apiKeyPrefix: string;
  apiKey: string;
}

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

export interface VectorSyncResult {
  enabled: boolean;
  syncedChunks: number;
  geminiChunks: number;
  mockOnlyChunks: number;
  totalPoints: number;
}

export interface VectorVerifyResult {
  connected: boolean;
  collectionCount: number;
  collections: string[];
  collectionExists: boolean;
  endpoint: string;
  collectionName: string;
  errorCategory: string | null;
  blockedStep: string | null;
  message: string | null;
}

export interface VectorSettings {
  provider: string;
  enabled: boolean;
  endpoint: string;
  collectionName: string;
  hasToken: boolean;
  tokenLast4: string | null;
  tokenSource: 'UiDpapi' | 'UserSecrets' | 'Environment' | 'Configuration' | 'None' | string;
  isValidated: boolean;
  lastValidatedAt: string | null;
}

export interface VectorSettingsUpdate {
  token?: string | null;
  clearToken?: boolean;
  enabled?: boolean;
  endpoint?: string | null;
  collectionName?: string | null;
}

export interface VectorTokenValidate {
  token?: string | null;
  endpoint?: string | null;
  collectionName?: string | null;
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

export interface DashboardSummary {
  projects: number;
  activeProjects: number;
  documents: number;
  chunks: number;
  images: number;
  chatSessions: number;
  chatMessages: number;
  vectorStore: {
    provider: string;
    enabled: boolean;
    hasToken: boolean;
    connected: boolean;
    pointCount: number;
    endpoint: string;
    collectionName: string;
    collectionExists: boolean;
    errorCategory: string | null;
    statusMessage: string | null;
  };
  ai: {
    hasApiKey: boolean;
    isValidated: boolean;
    isMock: boolean;
    defaultModel: string;
    defaultAnalysisMode: string;
    quotaTier: string;
  };
  todayUsage: {
    requests: number;
    tokens: number;
    activeModelRemainingRpd: number;
    activeModelLimitRpd: number;
    activeModelRemainingPercent: number;
  };
}

export interface ModelQuotaStatus {
  modelId: string;
  displayName: string;
  analysisMode: string;
  isEmbedding: boolean;
  usedTodayRequests: number;
  limitRpd: number;
  remainingRpd: number;
  remainingRpdPercent: number;
  usedLastMinuteRequests: number;
  limitRpm: number;
  remainingRpm: number;
  usedTodayTokens: number;
  usedLastMinuteTokens: number;
  limitTpm: number;
  remainingTpm: number;
  isRateLimited: boolean;
  cooldownSecondsRemaining: number;
}

export interface DailyUsagePoint {
  date: string;
  requests: number;
  tokens: number;
  errors: number;
  avgLatencyMs: number;
}

export interface ProjectUsageRow {
  projectId: number | null;
  projectCode: string;
  projectName: string;
  requests: number;
  tokens: number;
  avgLatencyMs: number;
}

export interface UsageSummary {
  quotaTier: string;
  activeModel: string;
  totalRequests: number;
  totalTokens: number;
  errorCount: number;
  avgLatencyMs: number;
  models: ModelQuotaStatus[];
  dailySeries: DailyUsagePoint[];
  byProject: ProjectUsageRow[];
}

export interface ChatTurnInput {
  role: 'user' | 'assistant';
  text: string;
  moduleName?: string | null;
  documents?: string[];
  outOfScope?: boolean;
}

export interface ChatRequest {
  question: string;
  sessionId?: string | null;
  documentName?: string | null;
  modelOverride?: string | null;
  analysisMode?: string | null;
  includeImages?: boolean;
  history?: ChatTurnInput[];
}

export interface ChatImage {
  imageId: number;
  url: string;
  caption: string;
  documentName: string;
  pageNumber: number;
  sectionTitle?: string | null;
  stepNumber?: number | null;
}

export interface ChatSource {
  documentName: string | null;
  moduleName: string;
  sectionTitle: string | null;
  startPage: number | null;
  endPage: number | null;
  score: number;
}

export interface ChatDocument {
  fileName: string;
  url: string;
  moduleName: string;
  contentType: string;
  sizeBytes: number;
  expiresAt: string;
}

export interface ChatUsage {
  promptTokens: number;
  outputTokens: number;
  totalTokens: number;
}

export interface ChatResponse {
  sessionId: string;
  messageId: number;
  inScope: boolean;
  reason: string;
  answer: string;
  steps: string[];
  images: ChatImage[];
  sources: ChatSource[];
  documents: ChatDocument[];
  modelUsed: string;
  analysisMode: string;
  usage: ChatUsage;
  latencyMs: number;
  topScore?: number | null;
  intent?: string | null;
  candidates?: { documentName: string; moduleName: string }[];
}

export interface ChatSessionSummary {
  sessionId: string;
  projectId: number;
  projectCode: string;
  projectName: string;
  moduleId: number | null;
  moduleName: string | null;
  title: string;
  source: 'Playground' | 'ExternalApi' | string;
  modelUsed: string;
  analysisMode: string;
  messageCount: number;
  totalTokens: number;
  createdAt: string;
  updatedAt: string;
}

export interface ChatSessionPage {
  items: ChatSessionSummary[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface ChatMessage {
  messageId: number;
  sessionId: string;
  role: 'user' | 'assistant' | string;
  content: string;
  steps: string[];
  images: ChatImage[];
  sources: ChatSource[];
  documents: ChatDocument[];
  inScope: boolean | null;
  reason: string | null;
  topScore: number | null;
  modelUsed: string | null;
  analysisMode: string | null;
  usage: ChatUsage | null;
  latencyMs: number | null;
  createdAt: string;
}

export interface ChatSessionDetail {
  session: ChatSessionSummary;
  messages: ChatMessage[];
}
