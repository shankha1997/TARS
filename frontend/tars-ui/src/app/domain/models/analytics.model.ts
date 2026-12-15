/** GET /api/analytics — spec docs/sdd/specs/analytics-page.md */
export type AnalyticsDays = 1 | 7 | 30 | 90;

export interface AnalyticsTotals {
  requests: number;
  promptTokens: number;
  outputTokens: number;
  totalTokens: number;
  failedRequests: number;
  successRate: number;
  avgLatencyMs: number;
  p95LatencyMs: number;
  sessions: number;
  messages: number;
  groundedAnswers: number;
  refusedAnswers: number;
  groundedRate: number;
  avgTopScore: number | null;
  uploads: number;
}

export interface AnalyticsSeriesPoint {
  bucket: string;
  requests: number;
  promptTokens: number;
  outputTokens: number;
  errors: number;
  avgLatencyMs: number;
}

export interface AnalyticsHeatCell {
  weekday: number;
  hour: number;
  requests: number;
}

export interface AnalyticsBreakdown {
  key: string;
  label: string;
  requests: number;
  promptTokens: number;
  outputTokens: number;
  totalTokens: number;
  avgLatencyMs: number;
  p95LatencyMs: number;
  errors: number;
}

export interface AnalyticsCount {
  key: string;
  count: number;
}

export interface AnalyticsBucket {
  label: string;
  count: number;
}

export interface AnalyticsChat {
  grounded: number;
  refused: number;
  reasons: AnalyticsCount[];
  scoreBuckets: AnalyticsBucket[];
  byMode: { key: string; count: number; avgTokens: number; avgLatencyMs: number }[];
  bySource: { key: string; sessions: number; messages: number }[];
  sessionLengths: AnalyticsBucket[];
  avgAnswerTokens: number;
  avgAnswerLatencyMs: number;
}

export interface AnalyticsKnowledge {
  uploads: number;
  byStatus: AnalyticsCount[];
  pages: number;
  ocrPages: number;
  skippedPages: number;
  chunks: number;
  byEmbeddingMode: AnalyticsCount[];
  totalBytes: number;
  avgBytes: number;
  perProject: { key: string; label: string; documents: number; chunks: number; images: number }[];
}

export interface AnalyticsError {
  createdAt: string;
  projectCode: string | null;
  operation: string;
  modelId: string;
  httpStatus: number;
  errorCode: string | null;
  latencyMs: number;
}

export interface Analytics {
  range: { from: string; to: string; previousFrom: string; days: number; hourly: boolean };
  overview: { current: AnalyticsTotals; previous: AnalyticsTotals };
  series: AnalyticsSeriesPoint[];
  heatmap: AnalyticsHeatCell[];
  byModel: AnalyticsBreakdown[];
  byOperation: AnalyticsBreakdown[];
  byProject: AnalyticsBreakdown[];
  byStatus: AnalyticsCount[];
  chat: AnalyticsChat;
  knowledge: AnalyticsKnowledge;
  recentErrors: AnalyticsError[];
}
