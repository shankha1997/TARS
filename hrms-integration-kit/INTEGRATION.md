# Connecting your existing Angular HRMS

The kit adds a **Help** button to your HRMS header. Its window opens on a **help assistant** that guides users through processes using the BRD/PRDs uploaded in TARS, and has a separate **Report a bug** button for the bug reporter. Two endpoints:

```
POST {SUPPORT_AGENT_API_URL}/api/hrms/knowledge/ask/stream   →   200 text/event-stream: status → delta/step → done { …same as /ask }   (assistant, kit since 2026-11-30)
POST {SUPPORT_AGENT_API_URL}/api/hrms/knowledge/ask          →   200 { answered, reason, answer, steps[], sources[] }   (assistant, older kits; the kit falls back to it on a 404)
POST {SUPPORT_AGENT_API_URL}/api/hrms/issues          →   202 Accepted { ticketId, ticketCode, status, trackingUrl }   (Report a bug)
```

The assistant only answers from the project's documents. Anything else (small talk, general knowledge, other software, attempts to change its rules) gets: *"That question is outside my knowledge…"*. If the project has no BRD/PRD in TARS yet, it says so. Upload BRDs per module in TARS → **Modules & BRDs**; the whole project's documents are searched, with the current page's module ranked first.

Before you start, register the HRMS in **Project Master** (TARS UI → `/projects`). The `projectCode` you choose there is what the widget sends. Unknown codes are rejected with `404`.

## 1. Copy the two files

Copy these into your HRMS, for example `src/app/support/`:

- `support-capture.interceptor.ts`: buffers the last 10 HTTP calls as cURL, the last 20 console errors and the user's last 50 steps (the **user journey**, see below).
- `support-header-widget.component.ts`: the standalone header button and modal.

Set the API address at the top of `support-capture.interceptor.ts`:

```ts
export const SUPPORT_AGENT_API_URL = 'http://localhost:5055'; // or https://support-api.your-company.com
```

## 2. Register the capture interceptor (last in the chain)

**Standalone (`app.config.ts`)**
```ts
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { supportCaptureInterceptor } from './support/support-capture.interceptor';

provideHttpClient(withInterceptors([authInterceptor, /* …yours… */, supportCaptureInterceptor]))
```

**NgModule (`app.module.ts`)**
```ts
import { SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER } from './support/support-capture.interceptor';

providers: [ /* your interceptors first */ SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER ]
```

Put it after your auth interceptor so captured cURLs include the `Authorization` header developers need to reproduce the call.

## 3. Exclude the TARS API URL from your JWT/auth interceptor

The TARS API doesn't use your HRMS token. Sending it there leaks the token and can trigger CORS preflight failures. Skip those requests in your auth interceptor:

```ts
import { SUPPORT_AGENT_API_URL, SKIP_SUPPORT_CAPTURE } from './support/support-capture.interceptor';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.url.startsWith(SUPPORT_AGENT_API_URL) || req.context.get(SKIP_SUPPORT_CAPTURE)) {
    return next(req);                     // no Authorization header for TARS
  }
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token()}` } }));
};
```

## 4. Place the button in your header

```ts
import { SupportHeaderWidgetComponent } from './support/support-header-widget.component';

@Component({ imports: [SupportHeaderWidgetComponent, /* … */], /* standalone header */ })
```
```html
<app-support-header-widget
  variant="icon"
  projectCode="HRMS"
  [reporterEmail]="currentUser.email"
  [reporterRole]="currentUser.role"
  tokenStorageKey="token"
  tokenStorage="localStorage" />
```

For NgModule apps, add `SupportHeaderWidgetComponent` to the module's `imports` array; it's standalone. If you want better module names, set `data: { moduleName: 'Leave Apply' }` on your routes. Otherwise the route title or the last URL segment is used.

### Make sure the report names the right screen
TARS matches a report to a module by its route, so the widget must know which screen is really on display.

| Input | Use it when | Example |
|---|---|---|
| `[routeProvider]` | Your menu shows screens without moving the router (`router.url` stays `/dashboard`) | `getActiveRoute = () => this.menu.activeLink` → `/territory/requisition/territory-requisition` |
| `[moduleNameProvider]` | Your header already shows the page title | `getModuleName = () => this.title.current` → `Territory Requisition` |
| `pageHintHeader` | Your requests carry the active menu in a header (default `Menu_url`) | used automatically when the router is on `/`, `/dashboard` or `/home` and no `routeProvider` is set |
| `[contextProvider]` | Reports can be made while a dialog is open | `() => ({ screenTitle, breadcrumb, dialogs: [{ title: 'Add Territory Requisition', component: 'AddTerritoryRequisitionComponent', openedFrom: '/territory/requisition/territory-requisition', openedBy: '+ Add New' }] })` — titles and component names only, never form values. TARS stores it with the ticket, shows "Reported inside: …", and the read-only reproduction opens that dialog first. |

Without a title provider, the widget names the screen after the TARS module whose route pattern matches. In the report form, **Not this page? Change** lets the reporter pick the right module from the project's modules (`GET /api/hrms/modules?projectCode=`).

### Sharing the reporter's session (JWT) for triage

When the widget can read the user's JWT, it sends it as `authToken` and finds the storage key holding it automatically. Whenever the reporter keeps the consent box ticked, it also sends a **full copy** of `localStorage`/`sessionStorage` (`authStorageSnapshot`, values up to 1 MB, 4 MB in total), even when no token was found. TARS then reproduces read-only bugs **as that user**:

1. It restores the storage snapshot (and the token key) before the HRMS loads, so route guards, user profile and menus behave exactly as for the reporter.
2. It sends the token on XHR/fetch calls to the HRMS and API hosts seen in the ticket, using the same header the HRMS uses. That header (for example `AuthToken: <jwt>` or `Authorization: Bearer <jwt>`) is learned from the captured calls.
3. If the widget couldn't read the token, the agent takes it from the HRMS's own captured API calls, or else from the storage snapshot (a key named like token/auth/jwt that holds a JWT).

| Your HRMS stores the token… | Configure the widget |
|---|---|
| `localStorage.setItem('token', jwt)` | `tokenStorageKey="token" tokenStorage="localStorage"` (default) |
| `sessionStorage.setItem('access_token', jwt)` | `tokenStorageKey="access_token" tokenStorage="sessionStorage"` |
| In memory / auth service | `[tokenProvider]="getToken" tokenStorage="header"` where `getToken = () => this.auth.token` |
| As JSON (`{"access_token":"…"}`) under a key | The widget extracts the JWT automatically. Prefer `tokenProvider` + `tokenStorage="header"` if the app parses that JSON on start-up. |

How the token is protected:
- It's encrypted at rest with ASP.NET Data Protection, and never returned by the API, the UI or emails.
- It's never sent to Gemini.
- It's never stored in the shared Playwright session file.
- It's deleted when the ticket closes, immediately for write/destructive bugs (which are never replayed), and when the JWT expires (24 h maximum if the token has no `exp`).
- The modal always shows the user a "Let support reproduce this as me" checkbox (on by default). Unticking it sends no token and no storage copy, and the agent uses the project's test login instead.
- The storage copy lives only inside the same encrypted bundle as the token and is deleted with it.

If the token is expired or rejected, the agent automatically falls back to the test login configured in Project Master. Set `App:MaskAuthHeadersInCurl=true` if captured cURLs shown to developers should not contain live `Authorization` values.

### User journey (what the user did before the report)

`SupportBufferService` records the user's last 50 steps from app start-up, kept in `sessionStorage['__tarsJourney']` so a reload doesn't lose them. It needs no extra wiring. The steps are:
- navigations (`pushState`, back/forward);
- clicks on controls: visible text up to 80 characters plus a selector (`#id` → `data-testid` → `formcontrolname` → `name` → `aria-label` → `tag:has-text('…')`), prefixed with `tbody tr:nth-child(n)` inside table rows;
- select, checkbox and date changes;
- dialogs and error toasts appearing, and console errors;
- every API call (method, URL, status).

The widget sends them as `userJourney[]`.

TARS uses the journey to replay the user's real read-only path instead of guessing. When the user clicked a write control (Approve/Save/Submit/Delete…) and a call failed right after it, TARS files the ticket as a write bug, does not replay it, and emails developers that exact failing request.

Privacy: typed text is sent as `[typed N chars]`. Only search/filter fields, selects, checkboxes and dates keep their value. Password fields are never recorded, table-cell clicks record only their position, and TARS's own window is ignored. The server also masks anything that looks like a JWT.

## 5. Allow your HRMS origin (CORS)

In `backend/Tars.Api/appsettings.json`, add the HRMS origin to `App:AllowedCorsOrigins`, then restart the API:

```json
"AllowedCorsOrigins": [ "http://localhost:4200", "http://localhost:4201", "https://hrms.your-company.com" ]
```

Any `localhost` / `127.0.0.1` origin is already allowed for local development.

## 6. Help assistant options

| Input | Default | Meaning |
|---|---|---|
| `[showAsk]` | `true` | `false` hides the assistant: the window opens straight on the bug reporter |
| `defaultTab` | `'ask'` | `'report'` opens on the bug reporter, with the assistant one click away |

Questions are rate-limited to 20 per minute per user IP (`Knowledge:RateLimitPerMinute`), logged in TARS's `KnowledgeQueries` table (question, module, answered / out of scope, sources; no tokens or screenshots), and never create tickets. "Still stuck? Report a bug" under an answer opens the bug reporter with the question pre-filled.

**Streaming (since 2026-11-30).** The widget asks through `POST /api/hrms/knowledge/ask/stream` with the browser's native `fetch` (server-sent events), so the answer appears while TARS writes it: "Searching the documents…" / "Writing the answer…" under the dots, then the text grows and the steps appear one by one; sources come with the final answer. Out-of-knowledge, "I can't act in the HRMS" and document replies arrive complete. Closing the window stops the answer ("Try again" asks again). Because it uses `fetch`, your HttpClient interceptors do not see this call (TARS's endpoint needs no HRMS token). Reverse proxies in front of TARS must not buffer `text/event-stream` (TARS sends `X-Accel-Buffering: no` and `Cache-Control: no-cache`). Against an older TARS without the stream endpoint the widget falls back to `/ask` by itself.

## Verify

1. Open any HRMS page and click **Help**. The window opens on "How can I help?".
2. Ask "How do I …?" about a process in an uploaded BRD or SOP: you get numbered steps and "From: <document> · <section>, p. N" (each source carries `documentName`, e.g. "Cluster Master - SOP.pdf", since a module can hold several documents; an older copy of the widget shows the module name instead). Ask "What is the weather today?": you get the out-of-knowledge reply.
   Ask "Give me the SOP of <module>": you get the original uploaded PDF as a card with **Open** (a 15-minute signed link to `GET /api/hrms/documents/{token}`); a request that fits several documents shows them as buttons, an unknown document says it was not found. Ask "Can you create a …?": the assistant says it cannot act in the HRMS and offers the steps. If TARS is unreachable, the widget retries once, then shows **Try again** (the question is kept).
3. Click **Report a bug**. Module and Page URL are pre-filled. Describe the problem (optionally paste a screenshot with Ctrl+V) and click **Submit issue**.
4. A `SUP-XXXX` badge appears. The ticket shows up live under **Support Tickets** in the TARS UI.

| Response | Meaning |
|---|---|
| `202` | Accepted; triage queued. Body includes `ticketCode` and `trackingUrl`. |
| `400` | Validation failed (e.g. description shorter than 5 characters, invalid screenshot). |
| `404` | `projectCode` isn't registered in Project Master. |
| `409` | The project is marked inactive. |
| `429` | (assistant only) Too many questions in a minute from this user. |
