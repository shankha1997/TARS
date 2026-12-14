import { Injectable, signal } from '@angular/core';
import { errorMessage } from '../interceptors/http-error.interceptor';

export type ToastKind = 'success' | 'error' | 'info';

export interface Toast {
  id: number;
  kind: ToastKind;
  title: string;
  message?: string;
}

@Injectable({ providedIn: 'root' })
export class ToastService {
  private seq = 0;
  readonly toasts = signal<Toast[]>([]);

  show(kind: ToastKind, title: string, message?: string, ms = 4200): void {
    const id = ++this.seq;
    this.toasts.update(list => [...list.slice(-4), { id, kind, title, message }]);
    setTimeout(() => this.dismiss(id), ms);
  }

  success(title: string, message?: string): void {
    this.show('success', title, message);
  }

  info(title: string, message?: string): void {
    this.show('info', title, message);
  }

  error(title: string, err?: unknown): void {
    this.show('error', title, err === undefined ? undefined : errorMessage(err), 6500);
  }

  dismiss(id: number): void {
    this.toasts.update(list => list.filter(t => t.id !== id));
  }
}
