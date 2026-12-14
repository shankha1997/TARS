import { AnalysisMode } from './ai-settings.model';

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
