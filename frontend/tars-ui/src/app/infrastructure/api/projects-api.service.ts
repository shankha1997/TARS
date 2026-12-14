import { Injectable, inject } from '@angular/core';
import { Project, ProjectApiKey, ProjectCreated, ProjectUpsert } from '../../domain/models';
import { ApiClientService } from './api-client.service';

@Injectable({ providedIn: 'root' })
export class ProjectsApiService {
  private readonly client = inject(ApiClientService);

  projects(): Promise<Project[]> {
    return this.client.get<Project[]>('/projects');
  }

  createProject(body: ProjectUpsert): Promise<ProjectCreated> {
    return this.client.post<ProjectCreated>('/projects', body);
  }

  updateProject(id: number, body: ProjectUpsert): Promise<Project> {
    return this.client.put<Project>(`/projects/${id}`, body);
  }

  deleteProject(id: number): Promise<void> {
    return this.client.del(`/projects/${id}`);
  }

  projectApiKey(id: number): Promise<ProjectApiKey> {
    return this.client.get<ProjectApiKey>(`/projects/${id}/api-key`);
  }

  rotateProjectApiKey(id: number): Promise<ProjectApiKey> {
    return this.client.post<ProjectApiKey>(`/projects/${id}/rotate-api-key`, {});
  }
}
