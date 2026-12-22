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
  /** Also speak a grounded answer: an "audio" event follows "done". */
  voice?: boolean;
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

export interface NarrationSegment {
  index: number;
  /** 0 = intro, otherwise the 1-based answer step. */
  stepNumber: number;
  text: string;
  startSec: number;
  endSec: number;
  imageIds: number[];
}

export interface Narration {
  messageId: number;
  audioBase64: string;
  contentType: string;
  durationSec: number;
  segments: NarrationSegment[];
}
