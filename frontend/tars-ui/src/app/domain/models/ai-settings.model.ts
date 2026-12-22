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

/** ElevenLabs key status for answer narration (spec answer-narration.md AC-8). The key itself never reaches the browser. */
export interface VoiceSettings {
  hasApiKey: boolean;
  apiKeySource: 'settings' | 'env' | null;
  apiKeyLast4: string | null;
  isValidated: boolean;
  lastValidatedAt: string | null;
  storedKeyUnreadable: boolean;
  voiceId: string;
  modelId: string;
}

export interface VoiceSettingsUpdate {
  apiKey?: string | null;
  clearApiKey?: boolean;
}

export interface VoiceKeyValidationResult {
  valid: boolean;
  message: string;
  apiKeyLast4: string | null;
  checkedAt: string;
}

/** Supabase connection of this TARS instance. The key and password never reach the browser. */
export interface SupabaseSettings {
  connected: boolean;
  source: 'settings' | 'env' | null;
  projectUrl: string | null;
  host: string | null;
  keyLast4: string | null;
}

export interface SupabaseConnect {
  projectUrl: string;
  secretKey: string;
  connectionString: string;
}

export interface SupabaseCheckResult {
  valid: boolean;
  message: string;
  schemaInstalled: boolean;
}
