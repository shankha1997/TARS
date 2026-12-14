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
