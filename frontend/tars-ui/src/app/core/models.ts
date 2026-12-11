export interface TeamMember {
  memberId: number;
  teamId: number;
  memberName: string;
  email: string;
  role: string;
}

export interface Team {
  teamId: number;
  teamName: string;
  leadName: string;
  leadEmail: string;
  createdAt: string;
  members: TeamMember[];
}

export interface TeamUpsert {
  teamName?: string | null;
  leadName: string;
  leadEmail: string;
}

export interface MemberCreate {
  memberName: string;
  email: string;
  role?: string | null;
}

export interface Project {
  projectId: number;
  projectCode: string;
  projectName: string;
  baseUrl: string;
  loginUrl: string | null;
  testUsername: string | null;
  hasPassword: boolean;
  authStorageStatePath: string | null;
  effectiveAuthStatePath: string;
  authStateExists: boolean;
  teamId: number | null;
  teamName: string | null;
  leadName: string | null;
  isActive: boolean;
  moduleCount: number;
  ticketCount: number;
  createdAt: string;
  updatedAt: string;
}

export interface ProjectUpsert {
  projectCode: string;
  projectName: string;
  baseUrl: string;
  loginUrl: string | null;
  testUsername: string | null;
  testPassword: string | null;
  clearPassword: boolean;
  authStorageStatePath: string | null;
  teamId: number | null;
  isActive: boolean;
}

export interface ProjectModule {
  moduleId: number;
  projectId: number;
  moduleName: string;
  routePattern: string;
  brdFileName: string | null;
  chunkCount: number;
  uploadedAt: string | null;
  /** Pages read from the BRD; null for BRDs indexed before page tracking (2026-11-28). */
  brdPageCount: number | null;
  /** Of those, pages read with Gemini OCR. */
  brdOcrPages: number | null;
  /** Every document indexed for the module (BRD, SOP, PRD…), in upload order. Totals above sum over these. */
  documents: ModuleDocument[];
}

/** One indexed document of a module (spec knowledge-accuracy.md). */
export interface ModuleDocument {
  fileName: string | null;
  chunkCount: number;
  pageCount: number | null;
  ocrPages: number | null;
  embeddingMode: 'gemini' | 'mock' | string | null;
  uploadedAt: string | null;
  /** The original file is stored, so the HRMS help chat can hand it out (uploads before 2026-11-30 need a re-upload). */
  hasFile: boolean;
}

export interface ModuleUpsert {
  moduleName: string;
  routePattern: string;
}

export interface Chunk {
  chunkId: number;
  chunkIndex: number;
  sectionTitle: string | null;
  chunkText: string;
  wordCount: number;
  startPage: number | null;
  endPage: number | null;
  /** File the chunk came from. */
  documentName: string | null;
}

export interface BrdUploadResult {
  moduleId: number;
  fileName: string;
  chunkCount: number;
  embeddingMode: 'gemini' | 'mock' | string;
  uploadedAt: string;
  pageCount: number;
  ocrPages: number;
  skippedPages: number;
  warnings: string[];
}

/** One row of the BRD/PRD upload log (every attempt, successful or failed). */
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
  embeddingMode: 'gemini' | 'mock' | string | null;
  warnings: string[];
  uploadedAt: string;
  /** Latest indexed upload of this file and its chunks are in use. */
  isCurrent: boolean;
  /** A newer upload of the same file replaced it. Indexed, not current and not replaced = the document was removed. */
  isReplaced: boolean;
}

export type TriageType = 'ExpectedBehavior' | 'ChangeRequest' | 'Bug' | 'SupportTool';
export type ActionType = 'ReadOnly' | 'WriteDestructive';

export interface TicketSummary {
  ticketId: number;
  ticketCode: string;
  projectId: number;
  projectCode: string;
  moduleName: string | null;
  routePath: string | null;
  description: string;
  reporterEmail: string | null;
  triageType: TriageType | null;
  actionType: ActionType | null;
  status: string;
  createdAt: string;
  updatedAt: string;
}

export interface SupportTicket {
  ticketId: number;
  ticketCode: string;
  projectId: number;
  moduleId: number | null;
  moduleName: string | null;
  routePath: string | null;
  pageUrl: string | null;
  reporterEmail: string | null;
  reporterRole: string | null;
  description: string;
  userScreenshotPath: string | null;
  triageType: TriageType | null;
  actionType: ActionType | null;
  status: string;
  violatedBrdRule: string | null;
  userExplanation: string | null;
  capturedCurl: string | null;
  responsePreview: string | null;
  devFixNote: string | null;
  reporterAuthTokenKey: string | null;
  reporterAuthTokenStorage: string | null;
  reporterAuthTokenExpiresAt: string | null;
  /** JSON: { screenTitle?, breadcrumb?, dialogs?: [{ title, component?, openedFrom? }] } captured by the HRMS widget. */
  pageContextJson?: string | null;
  /** JSON copy of userJourney (prefer TicketDetail.userJourney). */
  userJourneyJson?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface ReproStep {
  action: string;
  selector?: string | null;
  value?: string | null;
  url?: string | null;
}

export interface RecentApiCall {
  url: string | null;
  method: string | null;
  status: number | null;
  curl: string | null;
  responsePreview: string | null;
  timestamp: string | null;
}

/** One recorded step from the HRMS widget. Typed text arrives masked as "[typed N chars]". */
export interface JourneyEvent {
  at: string | null;
  type: 'navigate' | 'click' | 'input' | 'select' | 'dialog' | 'api' | 'error' | 'toast' | string;
  route: string | null;
  label?: string | null;
  selector?: string | null;
  tag?: string | null;
  value?: string | null;
  method?: string | null;
  url?: string | null;
  status?: number | null;
  dialog?: string | null;
}

export interface VerificationRun {
  runId: number;
  runType: string;
  passed: boolean;
  summary: string | null;
  consoleErrors: string | null;
  apiCurl: string | null;
  responsePreview: string | null;
  httpStatus: number | null;
  screenshotUrl: string | null;
  executedAt: string;
  /** What each replay step did, with its own screenshot (spec targeted-reproduction.md). */
  steps: RunStep[];
}

export interface RunStep {
  index: number;
  action: string;
  target: string | null;
  outcome: 'passed' | 'failed' | 'skipped' | 'blocked' | string;
  note: string | null;
  durationMs: number;
  screenshotUrl: string | null;
}

export interface TicketDetail {
  ticket: SupportTicket;
  projectCode: string;
  projectName: string;
  projectBaseUrl: string | null;
  moduleRoutePattern: string | null;
  team: Team | null;
  userScreenshotUrl: string | null;
  capturedHttpStatus: number | null;
  reproSteps: ReproStep[];
  consoleErrors: string[];
  recentApiCalls: RecentApiCall[];
  /** Reporter's recorded steps before the report, oldest first (spec user-journey-and-full-storage). */
  userJourney?: JourneyEvent[];
  runs: VerificationRun[];
  devVerifyUrl: string;
  hasReporterToken: boolean;
  reporterTokenUsable: boolean;
}

export interface DevConfirm {
  devEmail: string;
  isFixed: boolean;
  /** 'fixed' asks the reporter to confirm; 'notBug' closes the ticket (spec dev-not-a-bug.md). */
  outcome?: 'fixed' | 'notBug';
  fixNote: string;
}

/** Support records the reporter's answer (spec write-bug-confirmation-order AC-4). */
export interface ReporterConfirm {
  outcome: 'fixed' | 'broken';
  recordedBy: string;
  note: string;
}

export interface SimulateReplyResult {
  ticketCode: string;
  classification: 'Fixed' | 'NeedInfo' | 'WontFix' | string;
  status: string;
}

export interface HrmsIssue {
  projectCode: string;
  moduleName?: string | null;
  routePath?: string | null;
  pageUrl?: string | null;
  description: string;
  reporterEmail?: string | null;
  reporterRole?: string | null;
  screenshotBase64?: string | null;
  consoleErrors?: string[];
  recentApiCalls?: RecentApiCall[];
  authToken?: string | null;
  authTokenStorageKey?: string | null;
  authTokenStorage?: 'localStorage' | 'sessionStorage' | 'header' | null;
}

export interface HrmsIssueAccepted {
  ticketId: number;
  ticketCode: string;
  status: string;
  trackingUrl: string;
}

export interface DashboardSummary {
  teams: number;
  teamMembers: number;
  projects: number;
  modules: number;
  modulesWithBrd: number;
  tickets: number;
  openTickets: number;
  ticketsByStatus: Record<string, number>;
  mockGemini: boolean;
  mailEnabled: boolean;
}

