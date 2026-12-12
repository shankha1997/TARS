import { Routes } from '@angular/router';
import { ShellComponent } from './shared/layout/shell.component';

export const routes: Routes = [
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        title: 'Command Center · TARS',
        loadComponent: () => import('./features/dashboard/dashboard-page.component').then(m => m.DashboardPageComponent)
      },
      {
        path: 'projects',
        title: 'Projects & APIs · TARS',
        loadComponent: () => import('./features/projects/projects-page.component').then(m => m.ProjectsPageComponent)
      },
      {
        path: 'knowledge',
        title: 'Knowledge Base · TARS',
        loadComponent: () => import('./features/knowledge/knowledge-page.component').then(m => m.KnowledgePageComponent)
      },
      {
        path: 'playground',
        title: 'Chat Playground · TARS',
        loadComponent: () => import('./features/playground/playground-page.component').then(m => m.PlaygroundPageComponent)
      },
      {
        path: 'playground/:projectCode',
        title: 'Chat Playground · TARS',
        loadComponent: () => import('./features/playground/playground-page.component').then(m => m.PlaygroundPageComponent)
      },
      {
        path: 'history',
        title: 'Chat History · TARS',
        loadComponent: () => import('./features/history/history-page.component').then(m => m.HistoryPageComponent)
      },
      {
        path: 'settings',
        title: 'AI Settings & Usage · TARS',
        loadComponent: () => import('./features/settings/settings-page.component').then(m => m.SettingsPageComponent)
      }
    ]
  },
  { path: '**', redirectTo: 'dashboard' }
];
