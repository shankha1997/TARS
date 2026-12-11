import { Routes } from '@angular/router';
import { ShellComponent } from './shared/layout/shell.component';

export const routes: Routes = [
  {
    path: 'dev-verify/:ticketCode',
    title: 'Developer verification · TARS',
    loadComponent: () => import('./features/dev-verify/dev-verify-page.component').then(m => m.DevVerifyPageComponent)
  },
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'projects' },
      {
        path: 'projects', title: 'Project Master · TARS',
        loadComponent: () => import('./features/project-master/projects-page.component').then(m => m.ProjectsPageComponent)
      },
      {
        path: 'teams', title: 'Teams & Leads · TARS',
        loadComponent: () => import('./features/project-master/teams-page.component').then(m => m.TeamsPageComponent)
      },
      {
        path: 'modules', title: 'Modules & BRDs · TARS',
        loadComponent: () => import('./features/modules-rag/modules-page.component').then(m => m.ModulesPageComponent)
      },
      {
        path: 'tickets', title: 'Support Tickets · TARS',
        loadComponent: () => import('./features/tickets/tickets-page.component').then(m => m.TicketsPageComponent)
      },
      {
        path: 'tickets/:ticketCode', title: 'Ticket · TARS',
        loadComponent: () => import('./features/tickets/ticket-detail.component').then(m => m.TicketDetailComponent)
      },
      {
        path: 'integration', title: 'HRMS API & Kit · TARS',
        loadComponent: () => import('./features/hrms-api/integration-page.component').then(m => m.IntegrationPageComponent)
      }
    ]
  },
  { path: '**', redirectTo: 'projects' }
];
