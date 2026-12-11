# Prompt for the HRMS repository — "Report Issue" header button

Copy everything inside the fence below into your AI coding agent while it's working **in the HRMS Angular repository**.

```text
Add a "Report Issue" button to this HRMS app's top header that opens a modal where the user describes a
problem. Everything else (module name, page URL, route, recent API calls as cURL, console errors, and the
user's current JWT) must be captured automatically and posted to our Support Agent.

## Ready-made files (do not rewrite them; copy and wire them up)
Copy these two files from D:\TARS\hrms-integration-kit\ into src/app/support/ in this repo:
  - support-capture.interceptor.ts   (SupportBufferService, SKIP_SUPPORT_CAPTURE, supportCaptureInterceptor,
                                      SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER, SUPPORT_AGENT_API_URL)
  - support-header-widget.component.ts (standalone <app-support-header-widget>)
Also read D:\TARS\hrms-integration-kit\INTEGRATION.md for the contract.
The endpoint is POST {SUPPORT_AGENT_API_URL}/api/hrms/issues and returns 202 { ticketId, ticketCode, status, trackingUrl }.

## 1. Configuration
- Add `supportAgentApiUrl: 'http://localhost:5055'` to src/environments/environment.ts (and the production
  environment file with the real URL). In support-capture.interceptor.ts make SUPPORT_AGENT_API_URL read from
  that environment value instead of the hard-coded string.
- projectCode is "BERGER_HRMS" (registered in the Support Agent's Project Master with base URL
  http://localhost:4300). Put it in the environment file as `supportAgentProjectCode`.

## 2. HTTP interceptors
- Find how interceptors are registered (app.config.ts provideHttpClient(withInterceptors([...])) or
  HTTP_INTERCEPTORS in app.module.ts / a core module).
- Register the capture interceptor LAST, after the existing JWT/auth interceptor, so captured cURLs include the
  Authorization header:
    functional: supportCaptureInterceptor   |   class-based: SUPPORT_CAPTURE_INTERCEPTOR_PROVIDER
- In the existing JWT/auth interceptor, skip requests to the Support Agent: if
  `req.url.startsWith(environment.supportAgentApiUrl) || req.context.get(SKIP_SUPPORT_CAPTURE)` then
  `return next(req)` / `next.handle(req)` unchanged (no Authorization header, no refresh/401 redirect logic).
  Also make sure any global error interceptor doesn't log the user out or show a global error toast for
  Support Agent failures.

## 3. Find the JWT (critical — investigate, don't guess)
- Inspect the auth service, login flow and JWT interceptor to find EXACTLY where the access token lives:
  the storage (localStorage / sessionStorage / in memory / cookie) and the key name, and whether the stored
  value is the raw JWT or a JSON object.
- Configure the widget accordingly:
    raw JWT in localStorage under key K        → tokenStorageKey="K" tokenStorage="localStorage"
    raw JWT in sessionStorage under key K      → tokenStorageKey="K" tokenStorage="sessionStorage"
    in memory / signal / BehaviorSubject       → [tokenProvider]="getSupportToken" tokenStorage="header"
    JSON object under key K that the app parses at start-up
                                               → [tokenProvider] returning the JWT string, tokenStorage="header"
  where getSupportToken = () => this.authService.<accessToken getter> (arrow function so `this` is bound).
- If the token lives only in an HttpOnly cookie, stop and report that. The widget can't read it, so the Support
  Agent will fall back to its configured test login.
- Never log the token, never put it in a URL, and don't send the refresh token.

## 4. Place the button exactly where requested
- In the top header/toolbar component (it shows the page title + breadcrumb on the left, and on the right the
  icon buttons: location pin, notifications bell with badge, dark-mode moon, theme palette, then the user chip
  "Hi, <name> / <role>" and the logout button), insert the widget IMMEDIATELY TO THE LEFT OF THE LOCATION-PIN
  BUTTON, in the empty space before it.
- Use the icon variant so it matches the neighbouring square, rounded, light-grey icon buttons (same size,
  radius, spacing and hover). If the existing buttons are not 38px, adjust via CSS variables or a host class
  rather than editing the widget's internals. Add a tooltip "Report an issue".
- Import SupportHeaderWidgetComponent into the header component (standalone `imports`, or the NgModule's
  `imports` array — it is standalone).
- Template:
    <app-support-header-widget
        variant="icon"
        [projectCode]="supportProjectCode"
        [apiUrl]="supportApiUrl"
        [reporterEmail]="<current user's email>"
        [reporterRole]="<current user's role, e.g. DEPOT ADMIN>"
        tokenStorageKey="<from step 3>" tokenStorage="<from step 3>"
        [tokenProvider]="<only if needed>"
        [moduleNameProvider]="getModuleName"
        [routeProvider]="getActiveRoute" />
  Take the user email/role from the same auth/user service that renders "Hi, <name>".

## 5. Module name = the page title shown in the header
- The header already shows the page title (e.g. "Territory Requisition") with a breadcrumb
  ("Recruitment > Requisition (On role) > Territory Requisition"). Find the service/route data that provides it
  and pass `getModuleName = () => <current page title>` to [moduleNameProvider], so the modal shows exactly that
  title. Don't change existing routes just for this.

## 5b. Route = the screen the user is really on (critical)
- Known problem: on localhost:4200 the Territory Requisition screen was showing while `router.url` was still
  `/dashboard`, so reports were filed against the Dashboard (TARS tickets SUP-1022, SUP-1023).
- Investigate first and report the cause: does the menu open screens without navigating (component swap, a
  service holding the "current menu"), use `skipLocationChange`, or restore the last screen from storage?
- Then pass `getActiveRoute = () => <active menu link of the screen on display>` to [routeProvider], e.g. the
  `menu_link` of the selected menu from `Navigation/GetUserApplicableMenu`, or the value the app sends as the
  `Menu_url` header. It must change when the user switches screens and be a path like
  `/territory/requisition/territory-requisition`.
- If you can fix the routing so `router.url` follows the screen without side effects, do that too, but still wire
  [routeProvider].

## 5c. Never stay on "Submitting…" / "Sending…" (critical)
- If you keep your own copy of the widget, its submit request MUST have a timeout, like the kit's
  `.pipe(timeout(60000))` on POST /api/hrms/issues (the help-chat ask already has `timeout(45000)`).
- On timeout (an rxjs TimeoutError, not an HttpErrorResponse) or status 0, stop the spinner, re-enable the button
  and show: "TARS (support service) did not answer in time, so your report was NOT sent. Please try again in a
  moment." Keep the description and screenshot so the user can press Submit again.
- Ignore a second click while a submit is in flight.

## 5d. Full web storage + user journey (critical)

Send the full `localStorage`/`sessionStorage` as `authStorageSnapshot` whenever the reporter consents (even without a token), and
record the user's last 50 steps (`userJourney[]`) in `SupportBufferService`. Full instructions and acceptance criteria:
`docs/HRMS_JOURNEY_AND_STORAGE_PROMPT.md` (spec `docs/sdd/specs/user-journey-and-full-storage.md`).

## 6. Theme
- The app has a dark mode (moon button). Under the existing dark-theme class/selector, set the widget's CSS
  variables so the modal follows the theme: --sa-surface, --sa-surface-2, --sa-text, --sa-text-2, --sa-border,
  --sa-primary, --sa-primary-text, --sa-icon-bg (map them to the app's existing theme tokens).

## 7. Do NOT
- Don't change any existing API call, guard, route or business logic.
- Don't add new npm packages.
- Don't send the token anywhere except the Support Agent endpoint.

## Acceptance criteria
1. A new icon button appears directly left of the location-pin icon on every page with the header, styled
   like its neighbours, in both light and dark mode.
2. Clicking it opens the modal. "Module" shows the current page title (e.g. Territory Requisition), "Page URL"
   shows the full current URL, and both are read-only. The user only types the description (Ctrl+V pastes a
   screenshot).
3. The modal shows the "Let support reproduce this as me" checkbox when a token was found.
4. Submitting sends POST http://localhost:5055/api/hrms/issues with projectCode, moduleName, routePath,
   pageUrl, description, reporterEmail, reporterRole, recentApiCalls (with cURL), consoleErrors, authToken,
   authTokenStorageKey and authTokenStorage. The request has NO Authorization header.
5. The modal then shows the returned SUP-XXXX ticket code.
6. Existing HRMS requests still carry their Authorization header and behave exactly as before.
7. `ng build` succeeds with no new errors or warnings.
8. Opening Report a bug on Territory Requisition (reached from the side menu, after starting on the Dashboard)
   shows Module "Territory Requisition" and the request body has `routePath`
   "/territory/requisition/territory-requisition", not "/dashboard".
9. "Not this page? Change" next to Module lists the project's modules and the chosen one is sent.
10. With the TARS API stopped, Submit shows the "NOT sent" message within 60 s and the button works again; the
    description and screenshot are still there.
When done, report: where the JWT is stored (storage + key), the files changed, and a screenshot of the header.
```

## Before testing

- Start the TARS API (`dotnet run --project D:\TARS\backend\Tars.Api`) and make sure `BERGER_HRMS` exists in Project Master.
- `localhost:4300` is already allowed by CORS. For any non-localhost HRMS URL, add its origin to `App:AllowedCorsOrigins`.
