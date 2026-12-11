# Prompt for the HRMS repository — tell TARS which screen and which dialog a report came from

Copy everything inside the fence into your AI coding agent while it works **in the HRMS Angular repository**.
It builds on `docs/HRMS_REPORT_ISSUE_PROMPT.md` (the Report Issue widget is already installed).

```text
Problem to fix
When a user reports an issue while a dialog/modal is open (for example the "Add Territory Requisition" window on the
Territory Requisition screen), the TARS "Report Issue" widget does not know where the report came from:
- it sends router.url, which stayed "/dashboard" although the Territory Requisition screen was on display, and
- it has no idea that a dialog was open, which one, or which screen opened it.
TARS then matched the report to the Dashboard and checked the wrong page (TARS tickets SUP-1022, SUP-1023).

Goal
Whenever the widget opens, it must be able to ask the HRMS:
  1. the screen the user is on (route + title), even if a dialog covers it, and
  2. the stack of open dialogs (top-most last), each with a title and what opened it.

Do this
1. Investigate first and write down the findings in your final report:
   - How the side menu opens screens: real router navigation, `skipLocationChange`, a component swap inside the
     dashboard, or a screen restored from storage. Explain why router.url stays "/dashboard" on Territory Requisition.
   - How dialogs are opened: PrimeNG `DialogService` (DynamicDialog), `<p-dialog [(visible)]>`, `p-confirmDialog`,
     Angular Material `MatDialog`, SweetAlert, or custom overlays. List every mechanism you find.

2. Create `src/app/support/support-context.service.ts` (providedIn: 'root') that keeps the current context:
     interface SupportScreen { route: string; title: string; breadcrumb: string[] }
     interface SupportDialog { title: string; component?: string; openedFrom: string; openedBy?: string; openedAt: string }
     current(): { screen: SupportScreen; dialogs: SupportDialog[] }
   - screen.route = the active menu link of the screen on display, as a path like
     "/territory/requisition/territory-requisition" (same value the app sends as the `Menu_url` header). It must
     update when the user switches screens through the menu, breadcrumb, back button or a deep link.
   - screen.title / breadcrumb = exactly what the page header shows ("Territory Requisition",
     ["Recruitment", "Requisition (On role)", "Territory Requisition"]). Reuse the service that renders the header.
   - dialogs: push when a dialog opens, pop when it closes (including Esc, backdrop click, route change).
     - DialogService/DynamicDialog: wrap `open()` in one place (a small wrapper service) and record `header` and
       the component class name; remove on `onClose`/`onDestroy`.
     - Template dialogs (`<p-dialog>`, MatDialog): record in the shared dialog wrapper if one exists; otherwise
       add a generic fallback: a MutationObserver on document.body that lists visible elements matching
       `.p-dialog, .p-dynamic-dialog, .mat-mdc-dialog-container, [role="dialog"], [role="alertdialog"], .swal2-popup`
       and reads the title from `.p-dialog-title`, `[mat-dialog-title]`, `.swal2-title` or `aria-labelledby`.
     - IGNORE TARS's own window: anything inside `app-support-header-widget` or with class `sa-modal`.
     - openedFrom = screen.route at the moment the dialog opened.
     - openedBy = the visible text of the control the user clicked to open it (e.g. "+ Add New", trimmed, ≤ 100 chars).
       Record it from a capture-phase click listener on document (last clicked button/link text, kept for ~2 s) or from
       the place that calls open(). TARS clicks exactly this control to reopen the dialog read-only; without it TARS has
       to guess and may not reach the dialog.
   - Never store form values, tokens or personal data in this service — titles and component names only.

3. Wire it into the widget already in the header (inputs that exist today):
     <app-support-header-widget ...
        [routeProvider]="supportRoute"
        [moduleNameProvider]="supportTitle" />
     supportRoute = () => this.ctx.current().screen.route      // the screen UNDER any dialog
     supportTitle = () => this.ctx.current().screen.title      // e.g. "Territory Requisition" (never the dialog title)
   The module must be the screen's title, not the dialog's, because TARS matches modules by route and by this name.

4. Send the dialog stack to TARS through the widget's `[contextProvider]` input (first copy the updated
   `support-header-widget.component.ts` from D:\TARS\hrms-integration-kit\ over your copy; it exports the
   `SupportPageContext` type):
     supportContext = () => {
       const c = this.ctx.current();
       return { screenTitle: c.screen.title, breadcrumb: c.screen.breadcrumb,
                dialogs: c.dialogs.map(d => ({ title: d.title, component: d.component, openedFrom: d.openedFrom, openedBy: d.openedBy })) };
     }
   Bind it on the widget: `[contextProvider]="supportContext"`. Do not edit the widget file itself. The widget shows
   "Reporting from: Add Territory Requisition" under Module when a dialog is open.

5. Do NOT
   - change how screens or dialogs behave for users, or any API call, guard or business logic;
   - add npm packages;
   - capture form field values, tokens or anything personal in the context.

Acceptance criteria
1. Start on the Dashboard, open Territory Requisition from the side menu, click "+ Add New" so the
   "Add Territory Requisition" dialog is open, then open Report Issue → Report a bug:
   - Module shows "Territory Requisition" and Page/route is "/territory/requisition/territory-requisition";
   - `supportContext()` returns dialogs = [{ title: "Add Territory Requisition", openedFrom:
     "/territory/requisition/territory-requisition", ... }].
2. Close the dialog and report again: dialogs is empty, screen unchanged.
3. Switch to Territory Vacancy through the menu: screen.route/title follow immediately.
4. A browser refresh on a screen keeps the right route/title (or falls back to the real router state).
5. TARS's own support window never appears in `dialogs`.
6. `ng build` passes with no new errors or warnings.
Report: why router.url stayed "/dashboard", every dialog mechanism found, files changed, and the output of
`supportContext()` for criteria 1–3.
```

## What TARS does with it
- **Today:** `routeProvider` + `moduleNameProvider` file the report against the screen under the dialog, so module matching, BRD retrieval and the Playwright check use the right page.
- **With `contextProvider`:** the dialog stack is stored with the ticket (`pageContext`), the ticket page shows "Reported inside: Add Territory Requisition", triage knows the problem happened inside that dialog, and the read-only reproduction opens it first. TARS never clicks Save/Submit/Delete-type controls on the live HRMS.
