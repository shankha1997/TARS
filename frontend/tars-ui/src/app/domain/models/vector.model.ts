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
