import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from './config';
import {
  BrdUpload, BrdUploadResult, Chunk, DashboardSummary, DevConfirm, HrmsIssue, HrmsIssueAccepted, MemberCreate, ModuleUpsert,
  Project, ProjectModule, ProjectUpsert, ReporterConfirm, SimulateReplyResult, Team, TeamMember, TeamUpsert, TicketDetail, TicketSummary
} from './models';

/** Typed client for the TARS REST API. All methods return promises. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  readonly base = API_BASE_URL;

  private url(path: string): string { return `${this.base}/api${path}`; }
  private get<T>(path: string) { return firstValueFrom(this.http.get<T>(this.url(path))); }
  private post<T>(path: string, body: unknown) { return firstValueFrom(this.http.post<T>(this.url(path), body)); }
  private put<T>(path: string, body: unknown) { return firstValueFrom(this.http.put<T>(this.url(path), body)); }
  private del(path: string) { return firstValueFrom(this.http.delete<void>(this.url(path))); }

  // Dashboard
  summary() { return this.get<DashboardSummary>('/dashboard/summary'); }

  // Teams
  teams() { return this.get<Team[]>('/teams'); }
  createTeam(body: TeamUpsert) { return this.post<Team>('/teams', body); }
  updateTeam(id: number, body: TeamUpsert) { return this.put<Team>(`/teams/${id}`, body); }
  deleteTeam(id: number) { return this.del(`/teams/${id}`); }
  addMember(teamId: number, body: MemberCreate) { return this.post<TeamMember>(`/teams/${teamId}/members`, body); }
  removeMember(teamId: number, memberId: number) { return this.del(`/teams/${teamId}/members/${memberId}`); }

  // Projects
  projects() { return this.get<Project[]>('/projects'); }
  createProject(body: ProjectUpsert) { return this.post<Project>('/projects', body); }
  updateProject(id: number, body: ProjectUpsert) { return this.put<Project>(`/projects/${id}`, body); }
  deleteProject(id: number) { return this.del(`/projects/${id}`); }

  // Modules & RAG
  modules(projectId: number) { return this.get<ProjectModule[]>(`/projects/${projectId}/modules`); }
  createModule(projectId: number, body: ModuleUpsert) { return this.post<ProjectModule>(`/projects/${projectId}/modules`, body); }
  updateModule(projectId: number, moduleId: number, body: ModuleUpsert) { return this.put<ProjectModule>(`/projects/${projectId}/modules/${moduleId}`, body); }
  deleteModule(projectId: number, moduleId: number) { return this.del(`/projects/${projectId}/modules/${moduleId}`); }
  chunks(moduleId: number) { return this.get<Chunk[]>(`/modules/${moduleId}/chunks`); }
  removeDocument(moduleId: number, fileName: string) { return this.del(`/modules/${moduleId}/documents?fileName=${encodeURIComponent(fileName)}`); }
  brdUploads(projectId: number, moduleId?: number | null) {
    return this.get<BrdUpload[]>(`/projects/${projectId}/brd-uploads${moduleId ? `?moduleId=${moduleId}` : ''}`);
  }
  uploadBrd(moduleId: number, file: File) {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.post<BrdUploadResult>(`/modules/${moduleId}/brd`, form);
  }

  // Tickets
  tickets(projectId?: number | null) { return this.get<TicketSummary[]>(projectId ? `/tickets?projectId=${projectId}` : '/tickets'); }
  ticket(code: string) { return this.get<TicketDetail>(`/tickets/${encodeURIComponent(code)}`); }
  devConfirm(code: string, body: DevConfirm) { return this.post<{ ticketCode: string; status: string; reporterEmailed: boolean }>(`/tickets/${encodeURIComponent(code)}/dev-confirm`, body); }
  reporterConfirm(code: string, body: ReporterConfirm) { return this.post<{ ticketCode: string; status: string }>(`/tickets/${encodeURIComponent(code)}/reporter-confirm`, body); }
  rerun(code: string) { return this.post<{ ticketCode: string; status: string }>(`/tickets/${encodeURIComponent(code)}/rerun`, {}); }
  simulateReply(code: string, senderEmail: string | null, replyText: string) {
    return this.post<SimulateReplyResult>(`/tickets/${encodeURIComponent(code)}/simulate-dev-reply`, { senderEmail, replyText });
  }

  // HRMS intake
  submitIssue(body: HrmsIssue) { return this.post<HrmsIssueAccepted>('/hrms/issues', body); }
  get issuesEndpoint() { return this.url('/hrms/issues'); }

  /** Help assistant endpoint called by the HRMS support window (documented on the HRMS API & Kit page; TARS itself never asks). */
  get knowledgeEndpoint() { return this.url('/hrms/knowledge/ask'); }
  get knowledgeStreamEndpoint() { return this.url('/hrms/knowledge/ask/stream'); }
}
