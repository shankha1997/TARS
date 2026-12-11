# Prompt for the HRMS repository: send the full web storage and record the user journey

> Paste everything below the line into Claude Code (or another coding agent) opened in `D:\BERGER.HRMS\Berger.HRMS.fe.Angular`.
> TARS-side contract: `D:\TARS\docs\sdd\specs\user-journey-and-full-storage.md` and the `POST /api/hrms/issues` row in `D:\TARS\docs\sdd\API.md`.
> Reference implementation (copy from it; don't reinvent it): `D:\TARS\hrms-integration-kit\support-capture.interceptor.ts` and
> `D:\TARS\hrms-integration-kit\support-header-widget.component.ts`.

---

## Why

TARS (our AI support agent) could not reproduce ticket **SUP-1060** ("Stuck in this. Unable to approve." on
`/leave/attendance/leave-approval`). Two things were missing from our "Report a bug" submission:

1. **No web storage.** `submit()` in `src/app/support/support-header-widget.component.ts` sends only `authToken`. It never
   sends `authStorageSnapshot`, so TARS's headless browser does not start up the way the reporter's did (profile, menus, depot, filters…).
2. **No user journey.** TARS does not know what the user clicked. The real story was: the user opened Leave Approval, pressed
   **Approve** for one leave, and `POST /api/Holiday/ApproveRejectLeave` got **no response (status 0)**. TARS only had the
   last 10 API calls, so it guessed a button that does not exist, and the run ended "Inconclusive".

TARS's API already accepts both fields (`authStorageSnapshot`, `userJourney[]`). This task is only the HRMS side.

## Files to change (only these)

- `src/app/support/support-capture.interceptor.ts`: the `SupportBufferService` gets a journey recorder.
- `src/app/support/support-header-widget.component.ts`: the consent box, the storage snapshot and the payload.
- Reuse (read only) `src/app/support/support-context.service.ts` for the dialog selectors and the dialog-title selectors the app already uses
  (`DIALOG_SELECTOR`, `TITLE_SELECTORS`, including `.jf-modal__header-title`). Export them if they aren't exported yet; don't copy them.

No new npm packages. Don't change `app.config.ts`: `supportCaptureInterceptor` must stay LAST in `withInterceptors([...])`.

## 0. The bug submission must carry both (the goal of this task)

Recording is useless unless it reaches TARS. "Report a bug" has exactly one submission path: `submit()` in
`src/app/support/support-header-widget.component.ts` → `POST {supportAgentApiUrl}/api/hrms/issues`. The "Still stuck? Report a bug"
link in the assistant view opens the same form, so it uses the same `submit()`. If you find any other code that posts to
`/api/hrms/issues`, give it the same body.

After this task, the body `submit()` sends must be exactly this (new fields marked):

```ts
const token = this.shareSession ? this.readToken() : null;
const body = {
  projectCode: this.projectCode,
  moduleName: this.moduleName,
  routePath: this.routePath,
  pageUrl: this.pageUrl,
  pageContext: this.pageContext,
  description: this.description.trim(),
  reporterEmail: this.reporterEmail || null,
  reporterRole: this.reporterRole || null,
  screenshotBase64: this.screenshot,
  consoleErrors: this.buffer.consoleErrors(),
  recentApiCalls: this.buffer.recentApiCalls(),
  authToken: token,
  authTokenStorageKey: token ? this.tokenStorageKey : null,
  authTokenStorage: token ? this.tokenStorage : null,
  authStorageSnapshot: this.shareSession ? this.snapshotStorage() : null,   // NEW: full localStorage + sessionStorage, even without a token
  userJourney: this.buffer.userJourney()                                    // NEW: always sent (it holds no session data)
};
```

- Read both new fields **at submit time**, not when the window opens, so the storage is current and no step is lost.
- `userJourney` is sent even when the consent box is unticked. `authStorageSnapshot` is sent only when it is ticked.
- Keep the existing 60 s timeout, the "NOT sent" messages and the `complete` guard unchanged.
- Update the header comment of the component, which says "payload unchanged", to list `authStorageSnapshot` and `userJourney`.

Sections 1 and 2 explain how to build `snapshotStorage()` and `userJourney()`.

## 1. Send the FULL web storage on submit (critical)

In `support-header-widget.component.ts`:

1. Add a `snapshotStorage()` method, the same as the kit's: copy **every** key of `localStorage` and `sessionStorage` into
   `{ localStorage: Record<string,string>, sessionStorage: Record<string,string> }`. Skip only values over **1 MB** each, stop at
   **4 MB** in total (TARS's server enforces the same caps), and skip TARS's own keys `__tarsJourney` and `__supportAgentSeeded`.
   Wrap the whole thing in try/catch, so blocked storage gives `null` instead of an exception.
2. In `submit()`, add `authStorageSnapshot` and `userJourney` to the body exactly as in section 0. Keep `authToken`, `authTokenStorageKey`, `authTokenStorage` as they are (`tokenStorageKey="AccessToken"` in `header.html`).
   The snapshot must NOT depend on `token` being non-null. If the token isn't readable, TARS finds it in the snapshot.
3. Show the "Let support reproduce this as me (read-only)…" consent checkbox **always** (today it may be hidden when no token
   is found). Change the text to: *"Let support reproduce this as me (read-only). My current session and page storage are shared
   securely and deleted when the ticket closes."* Leave it ticked by default. When it is unticked, send neither the token nor the snapshot.
4. Under the description, change the attachment line to:
   *"Also attaches your last {{ journeyCount }} step(s) in the app, {{ apiCallCount }} recent API call(s) and {{ consoleErrorCount }} console error(s)."*
   and set `journeyCount = this.buffer.userJourney().length` when the window opens.

## 2. Record the user journey (critical)

In `support-capture.interceptor.ts`, extend `SupportBufferService` exactly like the kit does (port the code: the
`JourneyEvent` interface, `JOURNEY_STORAGE_KEY`, `startJourney()`, `checkRoute()`, `onClick()`, `onChange()`,
`pushJourney()`, `saveJourney()`, `userJourney()`, and the helpers `text`, `controlText`, `fieldLabel`, `dialogTitle`, `selectorFor`):

```ts
export interface JourneyEvent {
  at: string;                       // ISO time
  type: 'navigate' | 'click' | 'input' | 'select' | 'dialog' | 'api' | 'error' | 'toast';
  route: string;                    // location.pathname + hash when it happened
  label?: string;                   // visible control text (≤ 80), dialog title, toast/error text
  selector?: string;                // best Playwright selector (see below)
  tag?: string;
  value?: string;                   // see privacy rules
  method?: string; url?: string; status?: number;   // type 'api'
  dialog?: string;                  // title of the dialog the step happened in
}
```

What to record (keep the **last 50**, oldest first, and persist to `sessionStorage['__tarsJourney']` after each event so a reload doesn't lose them):

| Event | How |
|---|---|
| `navigate` | Wrap `history.pushState` / `history.replaceState` and listen to `popstate`. Record when `pathname + hash` changes. This also catches menu screens that don't move the Angular router. Also record the `Menu_url` route change if `ActiveMenuSessionService` exposes one. |
| `click` | One `document.addEventListener('click', …, true)` (capture phase). Use `target.closest(CLICKABLE)` (buttons, links, `[role=button\|menuitem\|tab\|option]`, `mat-option`, PrimeNG dropdown items `li.p-dropdown-item` / `li.p-select-option`, `.p-checkbox`, `td`, …). Ignore clicks into text fields (focusing isn't a step). |
| `select` / `input` | One `document.addEventListener('change', …, true)`. Native `<select>`: the selected option **text**. Checkbox/radio: `checked`/`unchecked`. |
| `dialog` / `toast` | One `MutationObserver(document.body, { childList: true, subtree: true })`. When an element matching the app's dialog selector (`.p-dialog, .p-dynamic-dialog, .mat-mdc-dialog-container, [role=dialog], .swal2-popup`, plus the app's `jf-modal`) or an error toast (`.p-toast-message-error, .toast-error, .swal2-icon-error`) appears, record it once (`WeakSet`) after a 150 ms delay so its title has rendered. |
| `api` | In `recordCall()`: push `{ type:'api', method, url (without query string), status }` for **every** call, not only the 10 kept for cURLs. |
| `error` | In the existing console/`error`/`unhandledrejection` hooks: push `{ type:'error', label: message (≤ 200) }`. |

**Selector rules** (`selectorFor`), first match wins:
1. `#id`, but only if the id is stable (no 3+ digit runs, not `pr_id_…`, `p-…`, `mat-…`, `cdk-…`, `ng-…`);
2. `[data-testid]`, `[data-test]`, `[formcontrolname]`, `[name]`, `[aria-label]` → `tag[attr='value']`;
3. `tag:has-text('Visible text')` when the text is ≤ 60 chars;
4. inside a table body, prefix with the row position: `tbody tr:nth-child(3) button:has-text('Approve')`. For `td`/`th`
   use the position only: `tbody tr:nth-child(3) td:nth-child(2)`.

Our shared button component (the one with `[loader]` / `(clicked)`, e.g. the report form's own button) renders a native
`<button>` inside a custom element. Record the native button. If its text is empty (icon buttons such as the row action
icons on Leave Approval), use `aria-label`, `title`, `mattooltip`/`ptooltip`, or the host's `hrmsTooltip`. **Check the Leave
Approval screen:** its row actions (View / Approve / Reject) must come out with a meaningful `label` and a selector that finds
them again. If they are icon-only without any label attribute, add an `aria-label` to those buttons in the Leave Approval template
(e.g. `aria-label="Approve leave"`). That is also an accessibility fix.

**Privacy rules (must hold):**
- Never record `input[type=password]`.
- Typed text becomes `"[typed N chars]"`. Keep the real value only for selects, checkboxes/radios, `date|month|week|time|datetime-local|number|search`
  inputs, and fields whose name/id/placeholder/formcontrolname/aria-label contains `search|filter|find`. Cap values at 100 chars.
- Don't record a label for table-cell clicks (cells often hold employee names); record their position only.
- Ignore everything inside TARS's own window (`app-support-header-widget, .sa-modal, .sa-backdrop` and the HRMS widget's own
  container/overlay classes, so opening the support window or typing the report is never recorded).
- Never put tokens in the journey (TARS also masks JWT-looking strings server-side).

### Target: what a correct journey looks like

For the SUP-1060 case (open Leave Approval → View a leave → Approve → the call fails), `userJourney` in the request body
should look like this (times shortened; your selectors depend on the template, but the shape and order must match):

```json
[
  { "at": "2026-11-28T10:25:55.120Z", "type": "navigate", "route": "/leave/attendance/leave-approval" },
  { "at": "2026-11-28T10:25:59.112Z", "type": "api", "route": "/leave/attendance/leave-approval",
    "method": "POST", "url": "https://…/api/Holiday/GetManagerLeaveList", "status": 200 },
  { "at": "2026-11-28T10:26:05.300Z", "type": "click", "route": "/leave/attendance/leave-approval",
    "label": "View", "tag": "button", "selector": "tbody tr:nth-child(1) button[aria-label='View leave']" },
  { "at": "2026-11-28T10:26:05.460Z", "type": "dialog", "route": "/leave/attendance/leave-approval", "label": "Leave Details" },
  { "at": "2026-11-28T10:26:12.010Z", "type": "input", "route": "/leave/attendance/leave-approval",
    "label": "Remarks", "tag": "textarea", "selector": "textarea[formcontrolname='remarks']",
    "value": "[typed 14 chars]", "dialog": "Leave Details" },
  { "at": "2026-11-28T10:26:20.870Z", "type": "click", "route": "/leave/attendance/leave-approval",
    "label": "Approve", "tag": "button", "selector": "button[aria-label='Approve leave']", "dialog": "Leave Details" },
  { "at": "2026-11-28T10:26:21.391Z", "type": "api", "route": "/leave/attendance/leave-approval",
    "method": "POST", "url": "https://…/api/Holiday/ApproveRejectLeave", "status": 0 },
  { "at": "2026-11-28T10:26:21.600Z", "type": "toast", "route": "/leave/attendance/leave-approval",
    "label": "Something went wrong. Please try again." }
]
```

Compare a real request against it. These are failures:
- a step with no `label` and no `selector`;
- a `selector` with a generated id (`#pr_id_12`, `#mat-input-3`);
- an `input` that shows the real text the user typed in a non-search field;
- an empty `route`;
- steps that are out of time order;
- any step caused by TARS's own support window.

### Known limits (accept these; don't try to fix them in this task)
- **Before start-up:** nothing that happens before the Angular app boots is recorded (for example the login page, if it is a separate app or a full page load).
- **Iframes:** clicks and dialogs inside an `<iframe>` (embedded reports, PDF viewers) are not seen.
- **Icon-only controls:** a control with no text, `aria-label`, `title` or tooltip is recorded with an empty label and a weak
  selector. Fix those controls with an `aria-label` where the reported screens need it (Leave Approval at least).
- **One journey per tab:** the journey lives in `sessionStorage`, so a new tab or window starts empty, and a report only carries
  the steps from the tab it was made in.
- **Last 50 steps only:** a long session keeps only the most recent steps (TARS's server keeps at most 60).
- **Custom widgets:** PrimeNG/Material dropdowns, date pickers and checkboxes that are not native inputs are recorded as
  `click`s on their items (e.g. `li.p-dropdown-item` with the option text), not as `select` steps. That is expected.
- **Not recorded by design:** mouse movement, scrolling, keystrokes, screen video and request bodies.

## 3. Do NOT
- Don't replay, buffer or log request bodies in the journey (the cURLs already carry them for the last 10 calls).
- Don't send the journey or storage anywhere except `POST {supportAgentApiUrl}/api/hrms/issues`.
- Don't record mouse moves, scrolls, keystrokes or the screen.
- Don't add packages or change unrelated files.

## Acceptance criteria (check them in the browser, then report what you ran)
1. Log in, open **Leave Management → Leave Approval**, open a leave (View), press **Approve**, then open Help → Report a bug.
   The form says it attaches N step(s) (N > 0).
2. In DevTools → Network, the `POST …/api/hrms/issues` request body has:
   - `authStorageSnapshot.localStorage` with **every** key that `Object.keys(localStorage)` lists (including `AccessToken`), and `sessionStorage` likewise, minus `__tarsJourney`/`__supportAgentSeeded`;
   - `userJourney` in time order with: `navigate` to `/leave/attendance/leave-approval`, a `click` with a label like "View"/"Approve" and a
     selector such as `tbody tr:nth-child(1) button[aria-label='Approve leave']`, the `dialog` title if one opened, and `api` entries
     including `POST …/Holiday/ApproveRejectLeave` with its status.
3. Unticking the consent box sends `authToken: null` and `authStorageSnapshot: null`. `userJourney` is still sent.
4. Typing into a remarks/reason box shows up as `[typed N chars]`, never the text. Typing in the search box keeps the text. The login password never appears.
5. Reload the page and report again: the steps from before the reload are still in `userJourney`.
6. Opening TARS's window and typing the report adds no journey steps.
7. In TARS (`http://localhost:4300/tickets/<code>`): the ticket shows a **User journey** card with those steps.
   If Approve failed, the ticket is triaged **Bug / WriteDestructive**, and developers get the `ApproveRejectLeave` cURL (no replay).
8. `ng build` passes with no new warnings.
9. Bug submission carries both fields. In DevTools → Network → `POST …/api/hrms/issues` → Payload:
   `authStorageSnapshot` is an object (not missing, not `null`) with non-empty `localStorage`, and `userJourney` is a non-empty array.
   Check it twice: once from **Report a bug**, once via the assistant's **Still stuck? Report a bug** link. Paste one trimmed payload
   in your report, with the token values replaced by `***`.
10. In the TARS API log line `HRMS issue accepted: SUP-…`, `storage snapshot` shows `N/M keys` (not `not sent`) and `journey`
    shows more than 0 steps.
