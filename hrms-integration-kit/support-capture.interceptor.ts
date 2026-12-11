/**
 * TARS — HTTP & console capture for an existing Angular HRMS (Angular 15+).
 *
 * Buffers the last 10 HTTP calls (status, 400-char response preview, ready-to-run cURL), the last
 * 20 browser console errors and the user's last 50 steps (navigations, clicks, selections, dialogs, error toasts,
 * API calls — "user journey"), so the "Report Issue" widget can attach them to POST /api/hrms/issues.
 * Journey privacy: control texts and selectors only; typed text becomes "[typed N chars]" (search/filter fields,
 * selects, checkboxes and dates keep their value); password fields are never recorded.
 *
 *   Standalone apps:  provideHttpClient(withInterceptors([authInterceptor, supportCaptureInterceptor]))
 *   NgModule apps:    providers: [..., SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER]   (register it LAST)
 *
 * Register it after your auth interceptor so Authorization headers appear in the captured cURL.
 */
import { Injectable, inject } from '@angular/core';
import {
  HTTP_INTERCEPTORS, HttpContextToken, HttpErrorResponse, HttpEvent, HttpHandler, HttpHandlerFn,
  HttpInterceptor, HttpInterceptorFn, HttpRequest, HttpResponse
} from '@angular/common/http';
import { Observable } from 'rxjs';
import { tap } from 'rxjs/operators';

/** Base URL of the TARS API. Requests to it are never captured. */
export const SUPPORT_AGENT_API_URL = 'http://localhost:5055';

/** Set on a request to keep it out of the buffer (used by the widget's own POST). */
export const SKIP_SUPPORT_CAPTURE = new HttpContextToken<boolean>(() => false);

/** Shape expected by POST /api/hrms/issues → recentApiCalls[]. */
export interface BufferedApiCall {
  url: string;
  method: string;
  status: number;
  curl: string;
  responsePreview: string;
  timestamp: string;
  durationMs: number;
}

/** One recorded user step, sent as POST /api/hrms/issues → userJourney[] (oldest first). Never form values or passwords. */
export interface JourneyEvent {
  at: string;
  type: 'navigate' | 'click' | 'input' | 'select' | 'dialog' | 'api' | 'error' | 'toast';
  route: string;
  label?: string;
  selector?: string;
  tag?: string;
  /** Selected option / checked state / date / search text; any other typed text is "[typed N chars]". */
  value?: string;
  method?: string;
  url?: string;
  status?: number;
  /** Title of the dialog the step happened in. */
  dialog?: string;
}

/** sessionStorage key of the journey (survives reloads; excluded from the storage snapshot). */
export const JOURNEY_STORAGE_KEY = '__tarsJourney';
const DIALOG_SELECTOR = '.p-dialog, .p-dynamic-dialog, .mat-mdc-dialog-container, [role="dialog"], [role="alertdialog"], .swal2-popup';
const DIALOG_TITLE_SELECTOR = '.p-dialog-title, [mat-dialog-title], .swal2-title, .modal-title, h1, h2, h3';
const TOAST_SELECTOR = '.p-toast-message-error, .toast-error, .ngx-toastr.toast-error, .swal2-icon-error, .mat-mdc-snack-bar-container.error, .snackbar-error';
const CLICKABLE = 'button, a, [role="button"], [role="menuitem"], [role="tab"], [role="option"], [role="checkbox"], [role="radio"], ' +
  'mat-option, li.p-dropdown-item, li.p-select-option, .p-dropdown, .p-select, .p-multiselect, .p-checkbox, .p-radiobutton, input[type="checkbox"], ' +
  'input[type="radio"], input[type="button"], input[type="submit"], summary, label, td, th';
/** TARS's own window is never recorded. */
const OWN_WINDOW = 'app-support-header-widget, .sa-modal, .sa-backdrop';

@Injectable({ providedIn: 'root' })
export class SupportBufferService {
  private readonly maxCalls = 10;
  private readonly maxErrors = 20;
  private readonly maxJourney = 50;
  private calls: BufferedApiCall[] = [];
  private errors: string[] = [];
  private journey: JourneyEvent[] = [];
  private lastRoute = '';

  constructor() {
    this.hookConsole();
    this.startJourney();
  }

  recordCall(req: HttpRequest<unknown>, status: number, body: unknown, startedAt: number): void {
    const url = absoluteUrl(req.urlWithParams);
    this.calls.push({
      url,
      method: req.method,
      status,
      curl: buildCurl(req),
      responsePreview: preview(body, 400),
      timestamp: new Date().toISOString(),
      durationMs: Date.now() - startedAt
    });
    if (this.calls.length > this.maxCalls) this.calls.shift();
    this.pushJourney({ type: 'api', method: req.method, url: url.split('?')[0], status });
  }

  recentApiCalls(): BufferedApiCall[] { return this.calls.map(c => ({ ...c })); }
  consoleErrors(): string[] { return [...this.errors]; }
  /** The user's last steps, oldest first (≤ 50). */
  userJourney(): JourneyEvent[] { return this.journey.map(e => ({ ...e })); }
  clear(): void { this.calls = []; this.errors = []; this.journey = []; this.saveJourney(); }

  private pushError(message: string): void {
    this.errors.push(`${new Date().toISOString()} ${message}`.slice(0, 2000));
    if (this.errors.length > this.maxErrors) this.errors.shift();
    this.pushJourney({ type: 'error', label: message.slice(0, 200) });
  }

  // ---------------- user journey ----------------
  private startJourney(): void {
    if (typeof window === 'undefined' || typeof document === 'undefined') return;
    try { this.journey = JSON.parse(sessionStorage.getItem(JOURNEY_STORAGE_KEY) ?? '[]') ?? []; } catch { this.journey = []; }
    this.checkRoute();
    // SPA navigations: wrap pushState/replaceState and listen to back/forward.
    for (const fn of ['pushState', 'replaceState'] as const) {
      const original = history[fn].bind(history);
      history[fn] = ((...args: Parameters<History['pushState']>) => { const r = original(...args); setTimeout(() => this.checkRoute()); return r; }) as History['pushState'];
    }
    window.addEventListener('popstate', () => this.checkRoute());
    document.addEventListener('click', e => this.onClick(e), true);
    document.addEventListener('change', e => this.onChange(e), true);
    // Dialogs and error toasts that appear.
    const seen = new WeakSet<Element>();
    const observer = new MutationObserver(records => {
      for (const r of records) r.addedNodes.forEach(n => {
        if (!(n instanceof Element)) return;
        const hits = [n, ...Array.from(n.querySelectorAll(`${DIALOG_SELECTOR}, ${TOAST_SELECTOR}`))].filter(el => el.matches(`${DIALOG_SELECTOR}, ${TOAST_SELECTOR}`));
        for (const el of hits) {
          if (seen.has(el) || el.closest(OWN_WINDOW)) continue;
          seen.add(el);
          setTimeout(() => {   // titles render a moment later
            if (el.matches(TOAST_SELECTOR)) this.pushJourney({ type: 'toast', label: text(el, 200) });
            else this.pushJourney({ type: 'dialog', label: text(el.querySelector(DIALOG_TITLE_SELECTOR) ?? el, 120) || 'Dialog' });
          }, 150);
        }
      });
    });
    const watch = () => observer.observe(document.body, { childList: true, subtree: true });
    if (document.body) watch(); else document.addEventListener('DOMContentLoaded', watch);
  }

  private checkRoute(): void {
    const route = location.pathname + location.hash;
    if (route === this.lastRoute) return;
    this.lastRoute = route;
    this.pushJourney({ type: 'navigate' });
  }

  private onClick(e: Event): void {
    const target = e.target instanceof Element ? e.target : null;
    if (!target || target.closest(OWN_WINDOW)) return;
    const el = target.closest(CLICKABLE) ?? target;
    if (el instanceof HTMLInputElement && (el.type === 'checkbox' || el.type === 'radio')) return;   // recorded on change
    if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement || el instanceof HTMLSelectElement) return;  // focusing a field is not a step
    // Table cells: position only (their text is often a person's name or other row data).
    const cell = el.tagName === 'TD' || el.tagName === 'TH';
    this.pushJourney({ type: 'click', label: cell ? undefined : controlText(el), selector: selectorFor(el), tag: el.tagName.toLowerCase(), dialog: dialogTitle(el) });
  }

  private onChange(e: Event): void {
    const el = e.target;
    if (!(el instanceof HTMLInputElement || el instanceof HTMLSelectElement || el instanceof HTMLTextAreaElement) || el.closest(OWN_WINDOW)) return;
    if (el instanceof HTMLInputElement && el.type === 'password') return;   // never
    const base = { label: fieldLabel(el), selector: selectorFor(el), tag: el.tagName.toLowerCase(), dialog: dialogTitle(el) };
    if (el instanceof HTMLSelectElement) {
      this.pushJourney({ type: 'select', ...base, value: (el.selectedOptions[0]?.text ?? el.value).trim().slice(0, 100) });
    } else if (el instanceof HTMLInputElement && (el.type === 'checkbox' || el.type === 'radio')) {
      this.pushJourney({ type: 'click', ...base, value: el.checked ? 'checked' : 'unchecked' });
    } else {
      const open = el instanceof HTMLInputElement && (['date', 'month', 'week', 'time', 'datetime-local', 'number', 'search'].includes(el.type) ||
        /search|filter|find/i.test(`${el.name} ${el.id} ${el.placeholder} ${el.getAttribute('formcontrolname') ?? ''} ${el.getAttribute('aria-label') ?? ''}`));
      this.pushJourney({ type: 'input', ...base, value: open ? el.value.slice(0, 100) : `[typed ${el.value.length} chars]` });
    }
  }

  private pushJourney(e: Omit<JourneyEvent, 'at' | 'route'>): void {
    if (typeof window === 'undefined') return;
    const clean = Object.fromEntries(Object.entries(e).filter(([, v]) => v !== undefined && v !== '')) as Omit<JourneyEvent, 'at' | 'route'>;
    this.journey.push({ at: new Date().toISOString(), route: location.pathname + location.hash, ...clean });
    if (this.journey.length > this.maxJourney) this.journey.splice(0, this.journey.length - this.maxJourney);
    this.saveJourney();
  }

  private saveJourney(): void {
    try { sessionStorage.setItem(JOURNEY_STORAGE_KEY, JSON.stringify(this.journey)); } catch { /* storage full or blocked */ }
  }

  private hookConsole(): void {
    if (typeof window === 'undefined') return;
    const original = console.error.bind(console);
    console.error = (...args: unknown[]) => {
      try { this.pushError(args.map(a => a instanceof Error ? `${a.name}: ${a.message}` : typeof a === 'string' ? a : safeJson(a)).join(' ')); } catch { /* ignore */ }
      original(...args);
    };
    window.addEventListener('error', e => this.pushError(`Uncaught ${e.message} at ${e.filename}:${e.lineno}`));
    window.addEventListener('unhandledrejection', e => this.pushError(`Unhandled rejection: ${e.reason instanceof Error ? e.reason.message : safeJson(e.reason)}`));
  }
}

function shouldSkip(req: HttpRequest<unknown>): boolean {
  return req.context.get(SKIP_SUPPORT_CAPTURE) || req.url.startsWith(SUPPORT_AGENT_API_URL);
}

function capture(buffer: SupportBufferService, req: HttpRequest<unknown>, stream: Observable<HttpEvent<unknown>>): Observable<HttpEvent<unknown>> {
  const started = Date.now();
  return stream.pipe(tap({
    next: ev => { if (ev instanceof HttpResponse) buffer.recordCall(req, ev.status, ev.body, started); },
    error: (err: unknown) => {
      const e = err as HttpErrorResponse;
      buffer.recordCall(req, e?.status ?? 0, e?.error ?? e?.message ?? String(err), started);
    }
  }));
}

/** Class-based interceptor (HTTP_INTERCEPTORS / withInterceptorsFromDi). */
@Injectable()
export class SupportCaptureInterceptor implements HttpInterceptor {
  constructor(private readonly buffer: SupportBufferService) {}

  intercept(req: HttpRequest<unknown>, next: HttpHandler): Observable<HttpEvent<unknown>> {
    return shouldSkip(req) ? next.handle(req) : capture(this.buffer, req, next.handle(req));
  }
}

export const SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER = { provide: HTTP_INTERCEPTORS, useClass: SupportCaptureInterceptor, multi: true };

/** Functional interceptor (withInterceptors). */
export const supportCaptureInterceptor: HttpInterceptorFn = (req: HttpRequest<unknown>, next: HttpHandlerFn) =>
  shouldSkip(req) ? next(req) : capture(inject(SupportBufferService), req, next(req));

// ---------------- helpers ----------------
function absoluteUrl(url: string): string {
  try { return new URL(url, window.location.origin).toString(); } catch { return url; }
}

function safeJson(v: unknown): string {
  try { return JSON.stringify(v); } catch { return String(v); }
}

function preview(body: unknown, max: number): string {
  if (body == null) return '';
  let s: string;
  if (typeof body === 'string') s = body;
  else if (typeof Blob !== 'undefined' && body instanceof Blob) s = `[blob ${body.type} ${body.size} bytes]`;
  else if (body instanceof ArrayBuffer) s = `[arraybuffer ${body.byteLength} bytes]`;
  else s = safeJson(body);
  return s.length > max ? s.slice(0, max) + '…' : s;
}

function text(el: Element, max: number): string {
  const t = ((el as HTMLElement).innerText ?? el.textContent ?? '').replace(/\s+/g, ' ').trim();
  return t.length > max ? t.slice(0, max) + '…' : t;
}

/** Visible text of a control (short), else its aria-label/title. Long text (e.g. a whole table row) is not a label. */
function controlText(el: Element): string | undefined {
  const t = text(el, 81);
  if (t && t.length <= 80) return t;
  return el.getAttribute('aria-label') || el.getAttribute('title') || el.getAttribute('mattooltip') || el.getAttribute('ptooltip') || undefined;
}

function fieldLabel(el: HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement): string | undefined {
  const byFor = el.id ? document.querySelector(`label[for="${CSS.escape(el.id)}"]`) : null;
  const label = byFor ?? el.closest('label');
  return (label ? text(label, 80) : '') || el.getAttribute('aria-label') || (el as HTMLInputElement).placeholder || el.getAttribute('formcontrolname') || el.name || undefined;
}

function dialogTitle(el: Element): string | undefined {
  const d = el.closest(DIALOG_SELECTOR);
  if (!d) return undefined;
  const t = d.querySelector(DIALOG_TITLE_SELECTOR);
  return (t ? text(t, 120) : '') || undefined;
}

/** A selector Playwright can use: stable id → data-testid → formcontrolname → name → aria-label → tag:has-text, scoped to a table row. */
function selectorFor(el: Element): string | undefined {
  const tag = el.tagName.toLowerCase();
  const q = (v: string) => v.replace(/'/g, "\\'");
  const id = el.id;
  if (id && !/\d{3,}|^(pr_id|p-|mat-|cdk-|ng-)/i.test(id)) return `#${CSS.escape(id)}`;
  for (const attr of ['data-testid', 'data-test', 'formcontrolname', 'name', 'aria-label']) {
    const v = el.getAttribute(attr);
    if (v && v.length <= 80) return `${tag}[${attr}='${q(v)}']`;
  }
  const isCell = tag === 'td' || tag === 'th';
  const label = isCell ? '' : text(el, 61);
  const own = isCell ? `${tag}:nth-child(${Array.from(el.parentElement?.children ?? []).indexOf(el) + 1})`
    : label && label.length <= 60 ? `${tag}:has-text('${q(label)}')` : undefined;
  const row = el.closest('tr');
  const body = row?.parentElement;
  if (row && body && body.tagName === 'TBODY') {
    const n = Array.from(body.children).indexOf(row) + 1;
    return `tbody tr:nth-child(${n}) ${own ?? tag}`;
  }
  return own;
}

function esc(s: string): string { return s.replace(/'/g, `'\\''`); }

export function buildCurl(req: HttpRequest<unknown>): string {
  const parts = [`curl -X ${req.method} '${esc(absoluteUrl(req.urlWithParams))}'`];
  const keys = req.headers.keys();
  keys.forEach(k => parts.push(`-H '${esc(k)}: ${esc((req.headers.getAll(k) ?? []).join(', '))}'`));
  const body = req.body;
  if (body != null) {
    let data: string | null = null;
    if (typeof body === 'string') data = body;
    else if ((typeof FormData !== 'undefined' && body instanceof FormData) || (typeof Blob !== 'undefined' && body instanceof Blob) || body instanceof ArrayBuffer) data = null;
    else if (typeof URLSearchParams !== 'undefined' && body instanceof URLSearchParams) data = body.toString();
    else {
      data = safeJson(body);
      if (!keys.some(k => k.toLowerCase() === 'content-type')) parts.push(`-H 'Content-Type: application/json'`);
    }
    parts.push(data != null ? `--data-raw '${esc(data)}'` : `# (binary / multipart body omitted)`);
  }
  if (req.withCredentials) parts.push(`# withCredentials=true: add your session cookie with -H 'Cookie: …'`);
  return parts.join(' \\\n  ');
}
