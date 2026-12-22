import { Routes } from '@angular/router';
import { ShellComponent } from './presentation/layout/shell/shell.component';

export const routes: Routes = [
  {
    path: '',
    component: ShellComponent,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'setup',
        title: 'Setup · TARS',
        loadComponent: () =>
          import('./presentation/features/setup/setup-page/setup-page.component').then(m => m.SetupPageComponent)
      },
      {
        path: 'dashboard',
        title: 'Command Center · TARS',
        loadComponent: () =>
          import('./presentation/features/dashboard/dashboard-page/dashboard-page.component').then(
            m => m.DashboardPageComponent
          )
      },
      {
        path: 'projects',
        title: 'Projects & API · TARS',
        loadComponent: () =>
          import('./presentation/features/projects/projects-page/projects-page.component').then(
            m => m.ProjectsPageComponent
          )
      },
      {
        path: 'knowledge',
        title: 'Knowledge Base · TARS',
        loadComponent: () =>
          import('./presentation/features/knowledge/knowledge-page/knowledge-page.component').then(
            m => m.KnowledgePageComponent
          )
      },
      {
        path: 'playground',
        title: 'Chat Playground · TARS',
        loadComponent: () =>
          import('./presentation/features/playground/playground-page/playground-page.component').then(
            m => m.PlaygroundPageComponent
          )
      },
      {
        path: 'playground/:projectCode',
        title: 'Chat Playground · TARS',
        loadComponent: () =>
          import('./presentation/features/playground/playground-page/playground-page.component').then(
            m => m.PlaygroundPageComponent
          )
      },
      {
        path: 'history',
        title: 'Chat History · TARS',
        loadComponent: () =>
          import('./presentation/features/history/history-page/history-page.component').then(
            m => m.HistoryPageComponent
          )
      },
      {
        path: 'analytics',
        title: 'Analytics · TARS',
        loadComponent: () =>
          import('./presentation/features/analytics/analytics-page/analytics-page.component').then(
            m => m.AnalyticsPageComponent
          )
      },
      {
        path: 'settings',
        title: 'AI Settings & Usage · TARS',
        loadComponent: () =>
          import('./presentation/features/settings/settings-page/settings-page.component').then(
            m => m.SettingsPageComponent
          )
      }
    ]
  },
  { path: '**', redirectTo: 'dashboard' }
];
