/**
 * TARS — "Help" header button + support window (standalone, Angular 15+). The window has two views:
 *   • Assistant (opens first) — step-by-step guidance from the project's BRD/PRDs, streamed while it is written
 *                               (POST {apiUrl}/api/hrms/knowledge/ask/stream, server-sent events; falls back to /ask on an
 *                               older TARS); anything outside those documents gets an "outside my knowledge" reply.
 *   • "Report a bug" button — the original issue capture (POST {apiUrl}/api/hrms/issues).
 *
 *   <app-support-header-widget
 *       variant="icon"                       // 'icon' = square header icon button, 'button' = labelled button
 *       projectCode="BERGER_HRMS"            // must exist in TARS → Project Master
 *       [reporterEmail]="user.email" [reporterRole]="user.role"
 *       tokenStorageKey="token" tokenStorage="localStorage"   // where your HRMS keeps its JWT
 *       [tokenProvider]="getToken"           // optional: () => string | null, overrides storage lookup
 *       defaultTab="ask" [showAsk]="true" />  // optional: which view opens first; [showAsk]="false" = bug reporter only
 *
 * Auto-filled: module name (deepest route data.moduleName → data.title → route title → breadcrumb/URL), page URL,
 * route path, last 10 API calls (cURL), last 20 console errors, the user's last 50 steps (journey) and — unless the user
 * opts out — the current JWT plus a full copy of localStorage/sessionStorage,
 * so TARS can reproduce read-only issues as this user. Posts to POST {apiUrl}/api/hrms/issues.
 *
 * Theme with CSS variables on any ancestor (e.g. your dark-theme class):
 *   --sa-surface, --sa-surface-2, --sa-text, --sa-text-2, --sa-border, --sa-primary, --sa-primary-text, --sa-icon-bg
 */
import { ChangeDetectorRef, Component, ElementRef, HostListener, Input, OnDestroy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, Router } from '@angular/router';
import { timeout } from 'rxjs';
import { JOURNEY_STORAGE_KEY, SKIP_SUPPORT_CAPTURE, SUPPORT_AGENT_API_URL, SupportBufferService } from './support-capture.interceptor';

interface IssueAccepted { ticketId: number; ticketCode: string; status: string; trackingUrl: string; }
/** documentName (e.g. "Cluster Master - SOP.pdf") is sent since 2026-11-29: a module can have a BRD, an SOP and a PRD. */
interface KnowledgeSource { moduleName: string; section: string | null; startPage: number | null; endPage: number | null; documentName?: string | null; }
/** The original uploaded document, opened through a short-lived signed link (since 2026-11-30). */
interface KnowledgeAttachment { documentName: string; moduleName: string; contentType: string; sizeBytes: number; downloadUrl: string; expiresAt: string; }
interface KnowledgeCandidate { documentName: string; moduleName: string; }
/** Inline figure/diagram/screenshot attached to an answer or specific step (since 2026-11-30). */
interface KnowledgeImage {
  imageId: number;
  url: string;
  caption: string;
  documentName: string;
  pageNumber: number;
  stepIndex?: number | null;
}
interface KnowledgeReply {
  queryId: number; answered: boolean; outOfScope: boolean;
  reason: 'answered' | 'outOfScope' | 'noDocuments' | 'document' | 'documentNotFound' | 'documentUnavailable' | 'actionUnsupported' | 'clarify';
  answer: string; steps: string[]; sources: KnowledgeSource[]; mode: 'gemini' | 'mock';
  intent?: string | null; attachments?: KnowledgeAttachment[] | null; candidates?: KnowledgeCandidate[] | null;
  images?: KnowledgeImage[] | null;
}
interface HistoryTurn {
  role: string; text: string; moduleName?: string | null; documents?: string[] | null; outOfScope?: boolean;
}
interface AskBody { projectCode: string; question: string; history: HistoryTurn[]; moduleName: string | null; routePath: string | null;
  pageUrl: string | null; reporterEmail: string | null; reporterRole: string | null; }
/** liveSteps: steps shown while the answer is still streaming (replaced by reply.steps when it is done). */
interface ChatTurn { role: 'user' | 'assistant'; text: string; reply?: KnowledgeReply; failed?: boolean; retry?: AskBody; liveSteps?: string[];
  moduleName?: string | null; documents?: string[] | null; outOfScope?: boolean; }
/** Thrown for a non-2xx reply of the stream endpoint (before any event), so it is handled like an HttpErrorResponse. */
class AskHttpError extends Error { constructor(readonly status: number, readonly serverError: string | null) { super(`HTTP ${status}`); } }
type TokenStorage = 'localStorage' | 'sessionStorage' | 'header';
/** A dialog open when the report was made (titles only). */
export interface SupportDialogContext { title: string; component?: string; openedFrom?: string; openedBy?: string; }
/** Where the report was made: the screen under any dialog, and the open dialogs (top-most last). */
export interface SupportPageContext { screenTitle?: string; breadcrumb?: string[]; dialogs?: SupportDialogContext[]; }

@Component({
  selector: 'app-support-header-widget',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <button type="button" [class]="variant === 'icon' ? 'sa-icon-btn' : 'sa-trigger'" (click)="openModal()"
            title="Help & support: ask how to do something or report an issue" aria-label="Help and support">
      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
        <path d="M21 12a9 9 0 1 1-4.2-7.6"/><path d="M9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3"/><path d="M12 17h.01"/>
      </svg>
      <span *ngIf="variant !== 'icon'">Help</span>
    </button>

    <div class="sa-backdrop" *ngIf="open" (click)="close()"></div>
    <section class="sa-modal" *ngIf="open" role="dialog" aria-modal="true" aria-labelledby="sa-title">
      <header class="sa-head">
        <div class="sa-head-text">
          <button type="button" class="sa-back" *ngIf="tab === 'report' && showAsk && !ticket" (click)="tab = 'ask'" aria-label="Back to the assistant">&larr; Back to help</button>
          <h2 id="sa-title">{{ tab === 'ask' ? 'How can I help?' : 'Report a bug' }}</h2>
          <p>{{ tab === 'ask' ? 'Ask how to do something in this application. Answers come from the official process documents.'
                              : 'Describe the problem. Page details are captured automatically.' }}</p>
        </div>
        <div class="sa-head-actions">
          <button type="button" class="sa-btn sa-secondary sa-bug" *ngIf="tab === 'ask'" (click)="tab = 'report'">
            <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path d="M8 2v4"/><path d="M16 2v4"/><path d="M9 9h6a3 3 0 0 1 3 3v3a6 6 0 0 1-12 0v-3a3 3 0 0 1 3-3Z"/><path d="M3 13h3"/><path d="M18 13h3"/>
            </svg>
            Report a bug
          </button>
          <button type="button" class="sa-x" (click)="close()" aria-label="Close">&times;</button>
        </div>
      </header>

      <!-- ===== Assistant (process guide): what the window opens on ===== -->
      <div class="sa-body sa-chat" *ngIf="tab === 'ask'" aria-live="polite">
        <div class="sa-chat-empty" *ngIf="chat.length === 0">
          <p class="sa-strong">How can I help?</p>
          <p class="sa-meta">Ask about any process, e.g. “How do I raise a Territory Requisition?” or “Who approves my leave?”.</p>
          <div class="sa-suggest">
            <button type="button" *ngFor="let s of suggestions" (click)="ask(s)" [disabled]="asking">{{ s }}</button>
          </div>
        </div>
        <ng-container *ngFor="let m of chat">
          <div class="sa-msg sa-user" *ngIf="m.role === 'user'">{{ m.text }}</div>
          <div class="sa-msg sa-bot" *ngIf="m.role === 'assistant'" [class.sa-oos]="m.reply && !m.reply.answered" [class.sa-fail]="m.failed">
            <span class="sa-tag" *ngIf="m.reply && !m.reply.answered">{{ tagFor(m.reply) }}</span>
            <div class="sa-answer">{{ m.text }}</div>
            <div class="sa-fig-grid" *ngIf="visibleImages(m.reply, null).length">
              <button type="button" class="sa-fig" *ngFor="let img of visibleImages(m.reply, null)" (click)="openZoom(img)" [title]="'Zoom diagram: ' + img.caption">
                <img [src]="img.url" [alt]="img.caption" loading="lazy" (error)="onImageError(img.url)" />
                <span class="sa-fig-cap">{{ img.caption }}</span>
                <span class="sa-fig-pill">{{ img.documentName }} · p. {{ img.pageNumber }}</span>
              </button>
            </div>
            <ol class="sa-steps" *ngIf="m.reply?.steps?.length">
              <li *ngFor="let s of m.reply!.steps; let i = index">
                <span>{{ s }}</span>
                <div class="sa-step-figs" *ngIf="visibleImages(m.reply, i + 1).length">
                  <button type="button" class="sa-fig sa-fig-step" *ngFor="let img of visibleImages(m.reply, i + 1)" (click)="openZoom(img)" [title]="'Zoom screenshot: ' + img.caption">
                    <img [src]="img.url" [alt]="img.caption" loading="lazy" (error)="onImageError(img.url)" />
                    <span class="sa-fig-cap">{{ img.caption }}</span>
                    <span class="sa-fig-pill">{{ img.documentName }} · p. {{ img.pageNumber }}</span>
                  </button>
                </div>
              </li>
            </ol>
            <div class="sa-meta sa-fig-expired" *ngIf="hasExpiredImages(m.reply)">One or more diagram previews expired or could not load — ask again to refresh.</div>
            <ol class="sa-steps" *ngIf="!m.reply && m.liveSteps?.length"><li *ngFor="let s of m.liveSteps">{{ s }}</li></ol>
            <a class="sa-file" *ngFor="let f of m.reply?.attachments ?? []" [href]="f.downloadUrl" target="_blank" rel="noopener" [attr.aria-label]="'Open ' + f.documentName">
              <span class="sa-file-name">{{ f.documentName }}</span><span class="sa-meta">{{ f.moduleName }} · {{ size(f.sizeBytes) }} · Open</span>
            </a>
            <div class="sa-suggest" *ngIf="m.reply?.candidates?.length">
              <button type="button" *ngFor="let c of m.reply!.candidates!" (click)="ask('Give me the ' + c.documentName)" [disabled]="asking">{{ c.documentName }}</button>
            </div>
            <div class="sa-sources" *ngIf="m.reply?.sources?.length">
              <span *ngFor="let s of m.reply!.sources">From: {{ sourceLabel(s) }}</span>
            </div>
            <button type="button" class="sa-btn sa-secondary" *ngIf="m.failed && m.retry" (click)="retryAsk(m)" [disabled]="asking">Try again</button>
            <button type="button" class="sa-link sa-link-plain" *ngIf="m.reply?.answered || m.failed || m.reply?.reason === 'documentNotFound' || m.reply?.reason === 'documentUnavailable'"
                    (click)="reportFromChat()">Still stuck? Report a bug</button>
          </div>
        </ng-container>
        <div class="sa-msg sa-bot sa-typing" *ngIf="asking && !live" aria-label="Answering">
          <i></i><i></i><i></i><span class="sa-status" *ngIf="phase">{{ phase === 'writing' ? 'Writing the answer…' : 'Searching the documents…' }}</span>
        </div>
      </div>

      <!-- ===== Report a bug (the original issue capture, unchanged) ===== -->
      <ng-container *ngIf="tab === 'report'">
      <div class="sa-body" *ngIf="!ticket; else done">
        <div class="sa-grid">
          <div class="sa-field">
            <span>Module
              <button type="button" class="sa-link sa-change" *ngIf="modules.length && !pickingModule" (click)="pickingModule = true">Not this page? Change</button>
            </span>
            <input *ngIf="!pickingModule" [value]="moduleName" readonly aria-label="Module" />
            <select *ngIf="pickingModule" [ngModel]="moduleName" (ngModelChange)="chooseModule($event)" aria-label="Choose the module">
              <option *ngFor="let m of modules" [value]="m.moduleName">{{ m.moduleName }}</option>
            </select>
            <em class="sa-from" *ngIf="topDialog">Reporting from: {{ topDialog }}</em>
          </div>
          <label class="sa-field"><span>Page URL</span><input class="sa-mono" [value]="pageUrl" readonly [title]="pageUrl" /></label>
        </div>
        <label class="sa-field">
          <span>What went wrong? <em>Ctrl+V to paste a screenshot</em></span>
          <textarea [(ngModel)]="description" (paste)="onPaste($event)" rows="5"
                    placeholder="What did you do, what did you expect, and what happened instead?"></textarea>
        </label>
        <div class="sa-shot" *ngIf="screenshot">
          <img [src]="screenshot" alt="Pasted screenshot" />
          <button type="button" class="sa-link" (click)="screenshot = null">Remove screenshot</button>
        </div>
        <label class="sa-consent">
          <input type="checkbox" [(ngModel)]="shareSession" />
          <span>Let support reproduce this as me (read-only). My current session and page storage are shared securely and deleted when the ticket closes.</span>
        </label>
        <p class="sa-meta">Also attaches your last {{ journeyCount }} step(s) in the app, {{ apiCallCount }} recent API call(s) and {{ consoleErrorCount }} console error(s).</p>
        <p class="sa-error" *ngIf="error">{{ error }}</p>
      </div>

      <ng-template #done>
        <div class="sa-body sa-done">
          <div class="sa-tick">&#10003;</div>
          <p>Thanks — your issue was received.</p>
          <span class="sa-badge">{{ ticket?.ticketCode }}</span>
          <p class="sa-meta">You'll get an email update. Keep this code for reference.</p>
        </div>
      </ng-template>
      </ng-container>

      <footer class="sa-foot">
        <form class="sa-composer" *ngIf="tab === 'ask'" (submit)="$event.preventDefault(); ask(question)">
          <input [(ngModel)]="question" name="question" maxlength="1000" placeholder="Type your question…" aria-label="Your question"
                 (keydown.enter)="$event.preventDefault(); ask(question)" />
          <button type="submit" class="sa-btn sa-primary" [disabled]="asking || question.trim().length < 3">Ask</button>
        </form>
        <ng-container *ngIf="tab === 'report'">
          <ng-container *ngIf="!ticket; else doneFoot">
            <button type="button" class="sa-btn sa-secondary" (click)="close()">Cancel</button>
            <button type="button" class="sa-btn sa-primary" [disabled]="submitting || description.trim().length < 5" (click)="submit()">
              {{ submitting ? 'Submitting…' : 'Submit issue' }}
            </button>
          </ng-container>
          <ng-template #doneFoot><button type="button" class="sa-btn sa-primary" (click)="close()">Done</button></ng-template>
        </ng-container>
      </footer>
    </section>

    <div class="sa-zoom-backdrop" *ngIf="zoomedImage" (click)="closeZoom()" role="dialog" aria-modal="true" aria-label="Image preview">
      <div class="sa-zoom-card" (click)="$event.stopPropagation()">
        <button type="button" class="sa-zoom-close" (click)="closeZoom()" aria-label="Close zoom">&times;</button>
        <img [src]="zoomedImage.url" [alt]="zoomedImage.caption" (error)="onImageError(zoomedImage.url); closeZoom()" />
        <div class="sa-zoom-foot">
          <span class="sa-fig-cap">{{ zoomedImage.caption }}</span>
          <span class="sa-fig-pill">{{ zoomedImage.documentName }} · p. {{ zoomedImage.pageNumber }}</span>
        </div>
      </div>
    </div>
  `,
  styles: [`
    :host { display: inline-flex; align-items: center; font-family: inherit;
      --_surface: var(--sa-surface, #fff); --_surface2: var(--sa-surface-2, #F1F5F9); --_text: var(--sa-text, #0F172A);
      --_text2: var(--sa-text-2, #64748B); --_border: var(--sa-border, #E2E8F0); --_primary: var(--sa-primary, #1E293B);
      --_primaryText: var(--sa-primary-text, #fff); --_iconBg: var(--sa-icon-bg, #F1F5F9); }
    .sa-icon-btn, .sa-trigger { display: inline-flex; align-items: center; justify-content: center; gap: 6px; height: 38px; border-radius: 10px;
      border: 1px solid var(--_border); background: var(--_iconBg); color: var(--_text); cursor: pointer; font: 500 13px inherit; }
    .sa-icon-btn { width: 38px; }
    .sa-trigger { padding: 0 12px; }
    .sa-icon-btn:hover, .sa-trigger:hover { box-shadow: 0 2px 6px rgba(15,23,42,.12); }
    .sa-backdrop { position: fixed; inset: 0; background: rgba(15,23,42,.35); backdrop-filter: blur(3px); z-index: 10000; }
    .sa-modal { position: fixed; left: 50%; top: 50%; transform: translate(-50%, -50%); width: min(560px, calc(100vw - 32px)); max-height: calc(100vh - 48px);
      display: flex; flex-direction: column; background: var(--_surface); color: var(--_text); border: 1px solid var(--_border); border-radius: 12px;
      box-shadow: 0 24px 48px -12px rgba(15,23,42,.35); z-index: 10001; font-size: 14px; text-align: left; }
    .sa-head { display: flex; justify-content: space-between; gap: 12px; padding: 18px 20px 14px; border-bottom: 1px solid var(--_border); }
    .sa-head h2 { margin: 0; font-size: 16px; font-weight: 600; }
    .sa-head p { margin: 2px 0 0; font-size: 12.5px; color: var(--_text2); }
    .sa-x { border: 0; background: none; font-size: 22px; line-height: 1; color: var(--_text2); cursor: pointer; }
    .sa-body { padding: 16px 20px; overflow-y: auto; display: flex; flex-direction: column; gap: 14px; }
    .sa-grid { display: grid; grid-template-columns: 1fr 1.4fr; gap: 12px; }
    .sa-field { display: flex; flex-direction: column; gap: 6px; font-size: 12.5px; font-weight: 500; }
    .sa-field em { font-style: normal; font-weight: 400; color: var(--_text2); margin-left: 4px; }
    .sa-field input, .sa-field textarea, .sa-field select { width: 100%; box-sizing: border-box; border: 1px solid var(--_border); border-radius: 6px; padding: 8px 10px;
      font: 13.5px inherit; color: var(--_text); background: var(--_surface); }
    .sa-field input[readonly] { background: var(--_surface2); color: var(--_text2); text-overflow: ellipsis; }
    .sa-field textarea { resize: vertical; min-height: 110px; line-height: 1.5; }
    .sa-field textarea:focus { outline: none; border-color: #2563EB; box-shadow: 0 0 0 3px rgba(37,99,235,.18); }
    .sa-mono { font-family: 'JetBrains Mono', ui-monospace, Consolas, monospace !important; font-size: 12px !important; }
    .sa-shot img { max-width: 100%; max-height: 180px; border: 1px solid var(--_border); border-radius: 6px; display: block; }
    .sa-link { border: 0; background: none; color: #BE123C; font-size: 12px; cursor: pointer; padding: 6px 0 0; }
    .sa-change { color: var(--sa-primary, #4F46E5); padding: 0; margin-left: 8px; font-weight: 500; text-decoration: underline; }
    .sa-from { font-style: normal; font-weight: 400; font-size: 12px; color: var(--_text2); }
    .sa-consent { display: flex; gap: 8px; align-items: flex-start; font-size: 12.5px; color: var(--_text2); line-height: 1.45; cursor: pointer; }
    .sa-consent input { margin-top: 2px; accent-color: var(--_primary); }
    .sa-meta { margin: 0; font-size: 12px; color: var(--_text2); }
    .sa-error { margin: 0; font-size: 12.5px; color: #BE123C; background: #FFF1F2; border: 1px solid #FECDD3; border-radius: 6px; padding: 8px 10px; }
    .sa-foot { display: flex; justify-content: flex-end; gap: 8px; padding: 12px 20px; border-top: 1px solid var(--_border); }
    .sa-btn { height: 34px; padding: 0 14px; border-radius: 6px; font: 500 13px inherit; cursor: pointer; border: 1px solid transparent; }
    .sa-primary { background: var(--_primary); color: var(--_primaryText); }
    .sa-primary:disabled { opacity: .5; cursor: not-allowed; }
    .sa-secondary { background: var(--_surface); color: var(--_text); border-color: var(--_border); }
    .sa-done { align-items: center; text-align: center; padding: 28px 20px; }
    .sa-done p { margin: 0; }
    .sa-tick { width: 44px; height: 44px; border-radius: 50%; display: grid; place-items: center; background: #ECFDF5; color: #047857; font-size: 20px; }
    .sa-badge { padding: 4px 12px; border-radius: 6px; background: var(--_surface2); border: 1px solid var(--_border); font: 600 15px ui-monospace, Consolas, monospace; }
    /* Assistant view + header actions */
    .sa-head-text { min-width: 0; }
    .sa-head-actions { display: flex; align-items: flex-start; gap: 8px; flex: none; }
    .sa-bug { display: inline-flex; align-items: center; gap: 6px; height: 30px; padding: 0 10px; font-size: 12.5px; }
    .sa-back { border: 0; background: none; padding: 0 0 4px; color: var(--_text2); font: 500 12px inherit; cursor: pointer; }
    .sa-back:hover { color: var(--_text); }
    .sa-chat { gap: 10px; height: min(420px, calc(100vh - 230px)); }
    .sa-chat-empty { margin: auto; text-align: center; display: flex; flex-direction: column; align-items: center; gap: 6px; }
    .sa-chat-empty p { margin: 0; }
    .sa-strong { font-weight: 600; font-size: 15px; }
    .sa-suggest { display: flex; flex-wrap: wrap; justify-content: center; gap: 6px; margin-top: 6px; }
    .sa-suggest button { border: 1px solid var(--_border); background: var(--_surface); color: var(--_text); border-radius: 999px; padding: 5px 11px; font: 500 12px inherit; cursor: pointer; }
    .sa-suggest button:hover:not(:disabled) { border-color: var(--_primary); }
    .sa-msg { max-width: 88%; padding: 9px 12px; border-radius: 12px; line-height: 1.55; overflow-wrap: anywhere; font-size: 13.5px; }
    .sa-user { align-self: flex-end; background: var(--_primary); color: var(--_primaryText); border-bottom-right-radius: 4px; }
    .sa-bot { align-self: flex-start; background: var(--_surface2); color: var(--_text); border: 1px solid var(--_border); border-bottom-left-radius: 4px; display: flex; flex-direction: column; gap: 6px; }
    .sa-oos { background: var(--sa-warning-bg, #FFFBEB); border-color: var(--sa-warning-border, #FDE68A); }
    .sa-fail { background: #FFF1F2; border-color: #FECDD3; }
    .sa-tag { font-size: 11.5px; font-weight: 600; color: var(--sa-warning, #B45309); }
    .sa-answer { white-space: pre-wrap; }
    .sa-steps { margin: 0; padding-left: 20px; display: flex; flex-direction: column; gap: 6px; }
    .sa-fig-grid, .sa-step-figs { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 8px; margin-top: 6px; }
    .sa-fig { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; padding: 6px; border-radius: 8px;
      border: 1px solid var(--_border); background: var(--_surface); color: inherit; text-align: left; cursor: zoom-in; }
    .sa-fig:hover { border-color: var(--_primary); box-shadow: 0 2px 8px rgba(15,23,42,.08); }
    .sa-fig img { width: 100%; max-height: 180px; object-fit: contain; border-radius: 5px; background: #fff; display: block; }
    .sa-fig-step img { max-height: 150px; }
    .sa-fig-cap { font-size: 11.5px; font-weight: 500; line-height: 1.35; }
    .sa-fig-pill { font-size: 10.5px; color: var(--_text2); background: var(--_surface2); border: 1px solid var(--_border); border-radius: 999px; padding: 1px 7px; }
    .sa-fig-expired { font-size: 11.5px; font-style: italic; }
    .sa-zoom-backdrop { position: fixed; inset: 0; background: rgba(15,23,42,.72); backdrop-filter: blur(2px); z-index: 10020;
      display: flex; align-items: center; justify-content: center; padding: 20px; }
    .sa-zoom-card { position: relative; max-width: min(92vw, 980px); max-height: 90vh; background: var(--_surface); color: var(--_text);
      border-radius: 12px; border: 1px solid var(--_border); padding: 14px; display: flex; flex-direction: column; gap: 10px;
      box-shadow: 0 24px 60px rgba(0,0,0,.45); }
    .sa-zoom-card img { max-width: 100%; max-height: 76vh; object-fit: contain; border-radius: 6px; background: #fff; }
    .sa-zoom-foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px; }
    .sa-zoom-close { position: absolute; top: 8px; right: 10px; width: 30px; height: 30px; border-radius: 50%; border: 1px solid var(--_border);
      background: var(--_surface); color: var(--_text); font-size: 20px; line-height: 1; cursor: pointer; display: grid; place-items: center; }
    .sa-sources { display: flex; flex-direction: column; gap: 2px; font-size: 11.5px; color: var(--_text2); }
    .sa-file { display: flex; flex-direction: column; gap: 2px; padding: 8px 10px; border-radius: 10px; border: 1px solid var(--_border, #E5E7EB);
      background: var(--_surface, #fff); color: inherit; text-decoration: none; }
    .sa-file:hover { border-color: var(--_primary); }
    .sa-file-name { font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .sa-link-plain { align-self: flex-start; padding: 0; color: var(--_primary); text-decoration: underline; }
    .sa-typing { flex-direction: row; align-items: center; gap: 4px; padding: 12px 14px; }
    .sa-status { margin-left: 6px; font-size: 12px; color: var(--_text2); }
    .sa-typing i { width: 6px; height: 6px; border-radius: 50%; background: var(--_text2); animation: sa-blink 1.2s infinite ease-in-out; }
    .sa-typing i:nth-child(2) { animation-delay: .15s; } .sa-typing i:nth-child(3) { animation-delay: .3s; }
    @keyframes sa-blink { 0%, 80%, 100% { opacity: .25; } 40% { opacity: 1; } }
    .sa-composer { display: flex; gap: 8px; width: 100%; }
    .sa-composer input { flex: 1; min-width: 0; box-sizing: border-box; border: 1px solid var(--_border); border-radius: 6px; padding: 8px 10px; font: 13.5px inherit; color: var(--_text); background: var(--_surface); }
    .sa-composer input:focus { outline: none; border-color: #2563EB; box-shadow: 0 0 0 3px rgba(37,99,235,.18); }
    @media (prefers-reduced-motion: reduce) { .sa-typing i { animation: none; opacity: .6; } }
    @media (max-width: 560px) { .sa-grid { grid-template-columns: 1fr; } .sa-bug { padding: 0 8px; } .sa-msg { max-width: 94%; } }
  `]
})
export class SupportHeaderWidgetComponent implements OnDestroy {
  @Input() projectCode = 'HRMS';
  @Input() reporterEmail = '';
  @Input() reporterRole = '';
  @Input() apiUrl = SUPPORT_AGENT_API_URL;
  @Input() variant: 'icon' | 'button' = 'icon';
  /** Where the HRMS keeps its JWT. Use tokenStorage="header" with tokenProvider for in-memory tokens. */
  @Input() tokenStorageKey: string | null = 'token';
  @Input() tokenStorage: TokenStorage = 'localStorage';
  /** Optional custom token getter (e.g. () => this.auth.accessToken). Takes precedence over storage lookup. */
  @Input() tokenProvider: (() => string | null | undefined) | null = null;
  /** Also share a copy of localStorage/sessionStorage so the agent's browser boots exactly like the reporter's. */
  @Input() shareStorageSnapshot = true;
  /** Optional: return the page title your header already shows (e.g. from a breadcrumb/title service). */
  @Input() moduleNameProvider: (() => string | null | undefined) | null = null;
  /**
   * Optional: return the route of the screen the user is really on (e.g. the active menu link). Use it when the
   * HRMS shows screens without moving its router (router.url stays /dashboard). Takes precedence over router.url.
   */
  @Input() routeProvider: (() => string | null | undefined) | null = null;
  /** Request header the HRMS uses to name the active menu (Berger HRMS: Menu_url); used when the router looks generic. */
  @Input() pageHintHeader = 'Menu_url';
  /**
   * Optional: where the report is made — screen title/breadcrumb and the open dialogs (top-most last), e.g.
   * { screenTitle: 'Territory Requisition', breadcrumb: [...], dialogs: [{ title: 'Add Territory Requisition', component, openedFrom }] }.
   * Titles and component names only: never pass form values or personal data.
   */
  @Input() contextProvider: (() => SupportPageContext | null | undefined) | null = null;
  /** Show the "Ask a question" tab (process guide). */
  @Input() showAsk = true;
  /** Which tab the window opens on. */
  @Input() defaultTab: 'ask' | 'report' = 'ask';

  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly buffer = inject(SupportBufferService);
  private readonly host = inject(ElementRef<HTMLElement>);
  /** Stream events arrive outside Angular's HttpClient: mark the view for check so OnPush/zoneless hosts update too. */
  private readonly cdr = inject(ChangeDetectorRef);

  open = false;
  tab: 'ask' | 'report' = 'ask';
  /** Kept while the page stays open, so reopening the window continues the conversation. */
  chat: ChatTurn[] = [];
  question = '';
  asking = false;
  /** Stream progress: what TARS is doing while no text has arrived yet. */
  phase: 'searching' | 'writing' | null = null;
  /** The bot bubble being filled while the answer streams (null until the first text arrives). */
  live: ChatTurn | null = null;
  private abort: AbortController | null = null;
  /** Set once the stream endpoint answers 404 (older TARS): the classic /ask is used for the rest of the page's life. */
  private streamUnsupported = false;
  readonly suggestions = ['How do I raise a Territory Requisition?', 'Who approves my request?', 'What does this page do?'];
  moduleName = '';
  pageUrl = '';
  routePath = '';
  description = '';
  screenshot: string | null = null;
  submitting = false;
  ticket: IssueAccepted | null = null;
  error = '';
  apiCallCount = 0;
  consoleErrorCount = 0;
  journeyCount = 0;
  hasToken = false;
  shareSession = true;
  /** The project's modules for the "Not this page? Change" picker (names and route patterns only). */
  modules: { moduleName: string; routePattern: string }[] = [];
  pickingModule = false;
  /** Screen + dialog context captured when the window opened (sent as pageContext). */
  pageContext: SupportPageContext | null = null;
  /** Currently enlarged figure/screenshot in the lightbox overlay. */
  zoomedImage: KnowledgeImage | null = null;
  private readonly brokenImageUrls = new Set<string>();
  get topDialog(): string { return this.pageContext?.dialogs?.[this.pageContext.dialogs.length - 1]?.title ?? ''; }

  openModal(): void {
    let r = this.route.root;
    while (r.firstChild) r = r.firstChild;
    const snap = r.snapshot;
    const routeTitle = typeof snap.routeConfig?.title === 'string' ? snap.routeConfig.title : (snap.title ?? '');
    const routerPath = this.router.url.split('?')[0].split('#')[0];
    this.routePath = this.currentRoute(routerPath);
    let provided: string | null | undefined = null;
    try { provided = this.moduleNameProvider?.(); } catch { provided = null; }
    // Route data/title describe the router's page; only trust them when the router is on the page being reported.
    const routeLabel = this.routePath === routerPath ? (snap.data?.['moduleName'] || snap.data?.['title'] || snap.data?.['breadcrumb'] || routeTitle) : '';
    this.moduleName = provided || routeLabel || this.humanize(this.routePath);
    this.pickingModule = false;
    this.pageContext = this.readContext();
    this.loadModules();
    this.pageUrl = window.location.href;
    this.description = '';
    this.screenshot = null;
    this.ticket = null;
    this.error = '';
    this.apiCallCount = this.buffer.recentApiCalls().length;
    this.consoleErrorCount = this.buffer.consoleErrors().length;
    this.journeyCount = this.buffer.userJourney().length;
    this.hasToken = !!this.readToken();
    this.shareSession = true;
    this.tab = this.showAsk ? this.defaultTab : 'report';
    this.open = true;
    this.scrollChat();
    setTimeout(() => (this.host.nativeElement as HTMLElement).querySelector<HTMLInputElement>('.sa-composer input')?.focus());
  }

  /** Closing the window stops an answer that is still streaming; the question can be asked again with "Try again". */
  close(): void {
    this.open = false;
    this.zoomedImage = null;
    this.abort?.abort('closed');
  }

  ngOnDestroy(): void { this.abort?.abort('destroyed'); }

  /** Process guide: asks TARS how to do something; the answer comes only from the project's BRD/PRDs. */
  ask(text: string): void {
    const question = (text ?? '').trim();
    if (question.length < 3 || this.asking) return;
    const history = this.buildHistory();
    this.chat = [...this.chat, { role: 'user', text: question }];
    this.question = '';
    this.asking = true;
    this.scrollChat();
    const body: AskBody = {
      projectCode: this.projectCode, question, history,
      moduleName: this.moduleName || null, routePath: this.routePath || null, pageUrl: this.pageUrl || null,
      reporterEmail: this.reporterEmail || null, reporterRole: this.reporterRole || null
    };
    this.sendQuestion(body, 0);
  }

  private buildHistory(): HistoryTurn[] {
    const valid = this.chat.filter(t => !t.failed);
    const kept: ChatTurn[] = [];
    for (let i = 0; i < valid.length; i++) {
      const cur = valid[i];
      const next = valid[i + 1];
      if (cur.role === 'user' && next?.role === 'assistant' && (next.outOfScope || next.reply?.outOfScope)) {
        i++;
        continue;
      }
      if (cur.role === 'assistant' && (cur.outOfScope || cur.reply?.outOfScope)) continue;
      kept.push(cur);
    }
    return kept.slice(-10).map(t => ({
      role: t.role,
      text: t.text,
      ...(t.role === 'assistant'
        ? { moduleName: t.moduleName ?? null, documents: t.documents ?? [], outOfScope: false }
        : { outOfScope: false })
    }));
  }

  private assistantTurn(reply: KnowledgeReply): ChatTurn {
    const docs = Array.from(new Set([
      ...(reply.sources ?? []).map(s => s.documentName?.trim()),
      ...(reply.attachments ?? []).map(a => a.documentName?.trim())
    ].filter((d): d is string => !!d)));
    const counts = new Map<string, number>();
    for (const s of reply.sources ?? []) {
      if (s.moduleName) counts.set(s.moduleName, (counts.get(s.moduleName) ?? 0) + 1);
    }
    let primaryModule: string | null = null;
    let bestCount = 0;
    for (const [name, count] of counts) {
      if (count > bestCount) { primaryModule = name; bestCount = count; }
    }
    if (!primaryModule) primaryModule = reply.attachments?.[0]?.moduleName ?? null;
    return {
      role: 'assistant',
      text: reply.answer,
      reply,
      moduleName: primaryModule,
      documents: docs,
      outOfScope: Boolean(reply.outOfScope)
    };
  }

  /** Streams the answer (spec assistant-streaming.md); an older TARS without the stream endpoint gets the classic /ask. */
  private sendQuestion(body: AskBody, attempt: number): void {
    if (this.streamUnsupported) { this.sendQuestionClassic(body, attempt); return; }
    this.streamQuestion(body, attempt);
  }

  /**
   * POST /api/hrms/knowledge/ask/stream with native fetch (keeps the HRMS's own HTTP interceptors and the support capture out,
   * like SKIP_SUPPORT_CAPTURE does for HttpClient). Events: status → delta / step (live text) → reset? → done | error.
   * The final bubble is always rendered from "done", so it is identical to what /ask returns.
   */
  private async streamQuestion(body: AskBody, attempt: number): Promise<void> {
    const abort = new AbortController();
    this.abort = abort;
    this.phase = 'searching';
    let timedOut = false;
    // No event for 30 s (or no answer within 90 s) = the same "took too long" reply as before.
    let idle = setTimeout(() => { timedOut = true; abort.abort('timeout'); }, 30000);
    const overall = setTimeout(() => { timedOut = true; abort.abort('timeout'); }, 90000);
    const touch = () => { clearTimeout(idle); idle = setTimeout(() => { timedOut = true; abort.abort('timeout'); }, 30000); };
    let finished = false;
    try {
      const res = await fetch(`${this.apiUrl}/api/hrms/knowledge/ask/stream`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'text/event-stream' },
        body: JSON.stringify(body),
        signal: abort.signal
      });
      if (!res.ok || !res.body) {
        const serverError = await res.json().then(j => (typeof j?.error === 'string' ? j.error : null)).catch(() => null);
        // 404 without TARS's JSON error = this TARS has no stream endpoint yet: use /ask from now on.
        if (res.status === 404 && !serverError) { this.streamUnsupported = true; this.sendQuestionClassic(body, attempt); finished = true; return; }
        throw new AskHttpError(res.status, serverError);
      }
      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let buffer = '';
      while (!finished) {
        const { value, done } = await reader.read();
        if (done) break;
        touch();
        buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, '\n');
        let cut: number;
        while (!finished && (cut = buffer.indexOf('\n\n')) >= 0) {
          const block = buffer.slice(0, cut);
          buffer = buffer.slice(cut + 2);
          let event = 'message', data = '';
          for (const line of block.split('\n')) {
            if (line.startsWith('event:')) event = line.slice(6).trim();
            else if (line.startsWith('data:')) data += (data ? '\n' : '') + line.slice(5).trimStart();
          }
          if (data) finished = this.onStreamEvent(event, JSON.parse(data), body);
        }
      }
      if (!finished) throw new AskHttpError(0, null);          // the connection ended without "done"
    } catch (err) {
      if (finished) return;
      if (abort.signal.aborted && !timedOut) { this.endStream(); this.failTurn('The answer was stopped because the window was closed. Tap Try again to ask again.', body); return; }
      const status = timedOut ? -1 : err instanceof AskHttpError ? err.status : 0;   // fetch rejects with a TypeError when offline / CORS
      if (status === 0 && attempt === 0 && !this.live) { this.phase = null; setTimeout(() => this.sendQuestion(body, 1), 1500); return; }
      this.endStream();
      this.failTurn(this.failureText(status, err instanceof AskHttpError ? err.serverError : null), status === 0 || status === -1 || status >= 500 ? body : undefined);
    } finally {
      clearTimeout(idle);
      clearTimeout(overall);
      if (this.abort === abort) this.abort = null;
    }
  }

  /** Applies one stream event; true when the stream is over (done / error). */
  private onStreamEvent(event: string, data: any, body: AskBody): boolean {
    switch (event) {
      case 'status':
        this.phase = data?.phase === 'writing' ? 'writing' : 'searching';
        break;
      case 'delta':
        this.liveTurn().text += String(data?.text ?? '');
        this.scrollChat();
        break;
      case 'step': {
        const turn = this.liveTurn();
        turn.liveSteps = [...(turn.liveSteps ?? []), String(data?.text ?? '')];
        this.scrollChat();
        break;
      }
      case 'reset':                                            // the model fell back: drop its half-written text
        if (this.live) this.chat = this.chat.filter(t => t !== this.live);
        this.live = null;
        break;
      case 'done': {
        const reply = data as KnowledgeReply;
        const final = this.assistantTurn(reply);
        this.chat = this.live ? this.chat.map(t => (t === this.live ? final : t)) : [...this.chat, final];
        this.endStream();
        this.scrollChat();
        return true;
      }
      case 'error':
        this.endStream();
        this.failTurn(typeof data?.error === 'string' ? data.error : 'Something went wrong while answering. Please try again.', body);
        return true;
    }
    this.cdr.markForCheck();
    return false;
  }

  /** The streaming bubble, created on the first text. */
  private liveTurn(): ChatTurn {
    if (!this.live) {
      this.live = { role: 'assistant', text: '', liveSteps: [] };
      this.chat = [...this.chat, this.live];
    }
    return this.live;
  }

  /** Ends the stream state; a half-written bubble is removed (a failure message replaces it). */
  private endStream(): void {
    if (this.live && !this.live.reply) this.chat = this.chat.filter(t => t !== this.live);
    this.live = null;
    this.phase = null;
    this.asking = false;
    this.cdr.markForCheck();
  }

  private failTurn(text: string, retry?: AskBody): void {
    this.chat = [...this.chat, { role: 'assistant', text, failed: true, retry }];
    this.asking = false;
    this.cdr.markForCheck();
    this.scrollChat();
  }

  private failureText(status: number, serverError: string | null): string {
    return status === 0 ? 'I could not reach the support service right now. Your question is kept — tap Try again.'
      : status === 429 ? 'You have asked a lot of questions in a short time. Please wait a minute and try again.'
      : status === -1 ? 'That took too long to answer. Please try again.'
      : serverError || 'Something went wrong while answering. Please try again.';
  }

  /** Classic one-shot POST /ask (older TARS). One automatic retry after a network failure (status 0), then "Try again". */
  private sendQuestionClassic(body: AskBody, attempt: number): void {
    this.phase = null;
    this.http.post<KnowledgeReply>(`${this.apiUrl}/api/hrms/knowledge/ask`, body, {
      context: new HttpContext().set(SKIP_SUPPORT_CAPTURE, true)
    }).pipe(timeout(45000)).subscribe({
      next: reply => { this.chat = [...this.chat, this.assistantTurn(reply)]; this.asking = false; this.cdr.markForCheck(); this.scrollChat(); },
      error: (err: HttpErrorResponse | Error) => {
        const status = err instanceof HttpErrorResponse ? err.status : -1;
        if (status === 0 && attempt === 0) { setTimeout(() => this.sendQuestionClassic(body, 1), 1500); return; }
        this.failTurn(this.failureText(status, (err as HttpErrorResponse).error?.error ?? null),
          status === 0 || status === -1 || status >= 500 ? body : undefined);
      }
    });
  }

  retryAsk(turn: ChatTurn): void {
    if (!turn.retry || this.asking) return;
    this.chat = this.chat.filter(t => t !== turn);
    this.asking = true;
    this.scrollChat();
    this.sendQuestion(turn.retry, 1);
  }

  tagFor(reply: KnowledgeReply): string {
    return reply.reason === 'noDocuments' ? 'No documents yet' : reply.reason === 'documentNotFound' ? 'Document not found'
      : reply.reason === 'documentUnavailable' ? 'Could not fetch the document' : 'Outside my knowledge';
  }

  size(bytes: number): string {
    return bytes >= 1048576 ? `${(bytes / 1048576).toFixed(1)} MB` : bytes >= 1024 ? `${Math.round(bytes / 1024)} KB` : `${bytes} B`;
  }

  /** "Still stuck?": switch to the issue form with the last question already written. */
  reportFromChat(): void {
    const lastQuestion = [...this.chat].reverse().find(t => t.role === 'user')?.text ?? '';
    if (!this.description.trim()) this.description = lastQuestion ? `I asked: "${lastQuestion}"\n\nWhat happened: ` : '';
    this.tab = 'report';
  }

  sourceLabel(s: KnowledgeSource): string {
    const pages = s.startPage == null ? '' : s.endPage == null || s.endPage === s.startPage ? `, p. ${s.startPage}` : `, p. ${s.startPage}–${s.endPage}`;
    // "Cluster Master - SOP.pdf · B. Cluster details, p. 6" (the document name already names the module); older TARS: module name.
    return `${s.documentName || s.moduleName}${s.section ? ' · ' + s.section : ''}${pages}`;
  }

  private scrollChat(): void {
    setTimeout(() => {
      const box = (this.host.nativeElement as HTMLElement).querySelector('.sa-chat');
      if (box) box.scrollTop = box.scrollHeight;
    });
  }

  visibleImages(reply: KnowledgeReply | undefined, stepIndex: number | null): KnowledgeImage[] {
    const list = reply?.images ?? [];
    if (list.length === 0) return [];
    const maxStep = reply?.steps?.length ?? 0;
    return list.filter(img => {
      if (this.brokenImageUrls.has(img.url)) return false;
      const normalized = img.stepIndex != null && img.stepIndex >= 1 && img.stepIndex <= maxStep ? img.stepIndex : null;
      return normalized === stepIndex;
    });
  }

  hasExpiredImages(reply: KnowledgeReply | undefined): boolean {
    const list = reply?.images ?? [];
    return list.some(img => this.brokenImageUrls.has(img.url));
  }

  onImageError(url: string): void {
    this.brokenImageUrls.add(url);
    this.cdr.markForCheck();
  }

  openZoom(img: KnowledgeImage): void {
    this.zoomedImage = img;
    this.cdr.markForCheck();
  }

  closeZoom(): void {
    this.zoomedImage = null;
    this.cdr.markForCheck();
  }

  @HostListener('document:keydown.escape')
  onEsc(): void {
    if (this.zoomedImage) { this.closeZoom(); return; }
    if (this.open) this.close();
  }

  onPaste(ev: ClipboardEvent): void {
    const items = ev.clipboardData?.items;
    if (!items) return;
    for (let i = 0; i < items.length; i++) {
      const item = items[i];
      if (!item.type.startsWith('image/')) continue;
      const file = item.getAsFile();
      if (!file) continue;
      ev.preventDefault();
      const reader = new FileReader();
      reader.onload = () => (this.screenshot = reader.result as string);
      reader.readAsDataURL(file);
      return;
    }
  }

  /** routeProvider → router.url, unless the router looks generic (/, /dashboard, /home) and the latest
   *  captured request names the active menu in the page-hint header (e.g. Menu_url: /territory/...). */
  private currentRoute(routerPath: string): string {
    let fromProvider: string | null | undefined = null;
    try { fromProvider = this.routeProvider?.(); } catch { fromProvider = null; }
    if (fromProvider && fromProvider.trim()) return this.asPath(fromProvider);
    if (!/^\/?(dashboard|home)?\/?$/i.test(routerPath) || !this.pageHintHeader) return routerPath;
    const header = this.pageHintHeader.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    for (const call of this.buffer.recentApiCalls().reverse()) {
      const m = new RegExp(`-H '${header}:\\s*([^']*)'`, 'i').exec(call.curl ?? '');
      if (m && m[1].trim()) return this.asPath(m[1].trim());
    }
    return routerPath;
  }

  private asPath(value: string): string {
    let v = value.trim();
    try { if (/^https?:\/\//i.test(v)) v = new URL(v).pathname; } catch { /* keep as is */ }
    v = v.split('?')[0].split('#')[0];
    return '/' + v.replace(/^\/+/, '');
  }

  /** Reads and trims the HRMS context: titles and component names only, capped in size. */
  private readContext(): SupportPageContext | null {
    let raw: SupportPageContext | null | undefined = null;
    try { raw = this.contextProvider?.(); } catch { raw = null; }
    if (!raw) return null;
    const cut = (s: unknown, n: number) => (typeof s === 'string' && s.trim() ? s.trim().slice(0, n) : undefined);
    const dialogs = (Array.isArray(raw.dialogs) ? raw.dialogs : [])
      .map(d => ({ title: cut(d?.title, 200), component: cut(d?.component, 150), openedFrom: cut(d?.openedFrom, 500), openedBy: cut(d?.openedBy, 100) }))
      .filter(d => !!d.title).slice(-5) as SupportDialogContext[];
    const breadcrumb = (Array.isArray(raw.breadcrumb) ? raw.breadcrumb : []).map(b => cut(b, 100)).filter((b): b is string => !!b).slice(0, 10);
    const ctx: SupportPageContext = { screenTitle: cut(raw.screenTitle, 200), breadcrumb, dialogs };
    return ctx.screenTitle || breadcrumb.length || dialogs.length ? ctx : null;
  }

  /** Loads the project's modules for the picker; on failure the picker simply stays hidden. */
  private loadModules(): void {
    this.http.get<{ moduleName: string; routePattern: string }[]>(`${this.apiUrl}/api/hrms/modules`, {
      params: { projectCode: this.projectCode }, context: new HttpContext().set(SKIP_SUPPORT_CAPTURE, true)
    }).subscribe({
      next: list => {
        this.modules = list ?? [];
        // No title provider: name the screen after the module whose route pattern matches.
        if (!this.moduleNameProvider) {
          const hit = this.modules.find(m => this.routeMatches(m.routePattern, this.routePath));
          if (hit) this.moduleName = hit.moduleName;
        }
      },
      error: () => { this.modules = []; }
    });
  }

  chooseModule(name: string): void {
    const m = this.modules.find(x => x.moduleName === name);
    if (!m) return;
    this.moduleName = m.moduleName;
    // A concrete route pattern becomes the route; wildcard patterns keep the captured route.
    if (!/[*:]/.test(m.routePattern)) this.routePath = m.routePattern;
  }

  private routeMatches(pattern: string, path: string): boolean {
    const norm = (p: string) => ('/' + (p || '').toLowerCase().replace(/^\/+|\/+$/g, ''));
    const rx = '^' + norm(pattern.replace(/\/:[^/]+/g, '/*')).replace(/[.+?^${}()|[\]\\]/g, '\\$&')
      .replace(/\*\*/g, '§').replace(/\*/g, '[^/]+').replace(/§/g, '.*') + '(/.*)?$';
    return new RegExp(rx, 'i').test(norm(path));
  }

  submit(): void {
    this.submitting = true;
    this.error = '';
    const token = this.shareSession ? this.readToken() : null;
    const where = token ? this.locateToken(token) : null;
    const body = {
      projectCode: this.projectCode,
      moduleName: this.moduleName,
      routePath: this.routePath,
      pageUrl: this.pageUrl,
      description: this.description.trim(),
      reporterEmail: this.reporterEmail || null,
      reporterRole: this.reporterRole || null,
      screenshotBase64: this.screenshot,
      consoleErrors: this.buffer.consoleErrors(),
      recentApiCalls: this.buffer.recentApiCalls(),
      authToken: token,
      authTokenStorageKey: where?.key ?? null,
      authTokenStorage: where?.storage ?? (token ? 'header' : null),
      // Full web storage whenever the reporter consents, with or without a token (TARS can find the token in it).
      authStorageSnapshot: this.shareSession && this.shareStorageSnapshot ? this.snapshotStorage() : null,
      userJourney: this.buffer.userJourney(),
      pageContext: this.pageContext
    };
    // Never stay on "Submitting…": if TARS does not answer in 60 s (e.g. it is restarting), stop and say so.
    this.http.post<IssueAccepted>(`${this.apiUrl}/api/hrms/issues`, body, {
      context: new HttpContext().set(SKIP_SUPPORT_CAPTURE, true)
    }).pipe(timeout(60000)).subscribe({
      next: res => { this.ticket = res; this.submitting = false; },
      error: (err: unknown) => {
        this.submitting = false;
        this.error = !(err instanceof HttpErrorResponse)
          ? 'TARS (support service) did not answer in time, so your report was NOT sent. Please try again in a moment.'
          : err.status === 0
            ? 'Could not reach TARS (support service), so your report was NOT sent. Please try again in a moment.'
            : err.error?.error || err.error?.title || `The issue could not be submitted (HTTP ${err.status}).`;
      }
    });
  }

  /** Reads the JWT from the provider or web storage. Handles JSON-wrapped values like {"access_token":"…"}. */
  private readToken(): string | null {
    let raw: string | null | undefined = null;
    try {
      if (this.tokenProvider) raw = this.tokenProvider();
      else if (this.tokenStorageKey && this.tokenStorage !== 'header') raw = window[this.tokenStorage].getItem(this.tokenStorageKey);
    } catch { return null; }
    if (!raw) return null;
    const value = raw.trim();
    if (value.startsWith('{') || value.startsWith('"')) {
      try {
        const parsed = JSON.parse(value);
        if (typeof parsed === 'string') return parsed;
        const found = parsed?.access_token ?? parsed?.accessToken ?? parsed?.token ?? parsed?.jwt ?? parsed?.idToken;
        return typeof found === 'string' ? found : null;
      } catch { return value; }
    }
    return value;
  }

  /** Where the token actually lives: the configured key if it holds it, otherwise the first storage entry containing it. */
  private locateToken(token: string): { storage: 'localStorage' | 'sessionStorage'; key: string } | null {
    const stores: ('localStorage' | 'sessionStorage')[] = this.tokenStorage === 'sessionStorage' ? ['sessionStorage', 'localStorage'] : ['localStorage', 'sessionStorage'];
    try {
      if (this.tokenStorageKey && this.tokenStorage !== 'header' && window[this.tokenStorage].getItem(this.tokenStorageKey)?.includes(token))
        return { storage: this.tokenStorage, key: this.tokenStorageKey };
      for (const s of stores) {
        const store = window[s];
        for (let i = 0; i < store.length; i++) {
          const key = store.key(i);
          if (key && store.getItem(key)?.includes(token)) return { storage: s, key };
        }
      }
    } catch { /* storage blocked */ }
    return null;
  }

  /** Copies all web storage (values ≤ 1 MB, ≤ 4 MB total — TARS's server caps) so the agent's browser starts exactly
   *  like the reporter's. TARS's own keys (journey, seeding flag) are left out. */
  private snapshotStorage(): { localStorage: Record<string, string>; sessionStorage: Record<string, string> } | null {
    let total = 0;
    const skip = new Set([JOURNEY_STORAGE_KEY, '__ethanJourney', '__supportAgentSeeded']);
    const copy = (store: Storage): Record<string, string> => {
      const out: Record<string, string> = {};
      for (let i = 0; i < store.length; i++) {
        const key = store.key(i);
        const value = key ? store.getItem(key) : null;
        if (!key || skip.has(key) || value == null || value.length > 1_000_000 || total + value.length > 4_000_000) continue;
        out[key] = value;
        total += value.length;
      }
      return out;
    };
    try { return { localStorage: copy(window.localStorage), sessionStorage: copy(window.sessionStorage) }; }
    catch { return null; }
  }

  private humanize(path: string): string {
    const seg = path.split('/').filter(s => s && !/^\d+$/.test(s) && !/^[0-9a-f-]{16,}$/i.test(s)).pop() || 'Home';
    return seg.replace(/[-_]+/g, ' ').replace(/\b\w/g, c => c.toUpperCase());
  }
}
