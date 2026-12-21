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
    /** ElevenLabs key configured on the API (answer narration). */
    voiceEnabled?: boolean;
  };
  todayUsage: {
    requests: number;
    tokens: number;
    activeModelRemainingRpd: number;
    activeModelLimitRpd: number;
    activeModelRemainingPercent: number;
  };
}
