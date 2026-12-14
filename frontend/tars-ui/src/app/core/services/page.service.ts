import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { IconName } from '../../domain/models';

export interface PageAction {
  label: string;
  icon?: IconName;
  run: () => void;
  disabled?: boolean;
}

export interface PageHeader {
  section: string;
  title: string;
  action?: PageAction | null;
}

/** Lets each routed page set the top-bar breadcrumb, title and contextual primary action. */
@Injectable({ providedIn: 'root' })
export class PageService {
  readonly header = signal<PageHeader>({ section: '', title: '' });

  set(header: PageHeader, destroyRef?: DestroyRef): void {
    this.header.set(header);
    destroyRef?.onDestroy(() => {
      if (this.header() === header) this.header.set({ section: '', title: '' });
    });
  }

  setAction(action: PageAction | null): void {
    this.header.update(h => ({ ...h, action }));
  }
}

/** Convenience for components: `usePage({ section, title, action })` inside an injection context. */
export function usePage(header: PageHeader): PageService {
  const svc = inject(PageService);
  svc.set(header, inject(DestroyRef));
  return svc;
}
