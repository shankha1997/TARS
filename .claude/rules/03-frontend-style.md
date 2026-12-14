---
paths:
  - "frontend/**/*.ts"
  - "frontend/**/*.html"
  - "frontend/**/*.scss"
---

# Frontend Style (Angular 22 + Sushi design system)

## Sushi Tokens Only
- **Rule:** Colours, radii, shadows and motion come from semantic tokens in `frontend/tars-ui/src/styles.scss` (built on Zomato's Sushi ramps, same as Neemo). No raw hex/rgb in components (the PostToolUse hook rejects them). Need a new colour? Add a semantic token for both light and `[data-theme='dark']`.
- **Example:** `.badge { background: var(--accent-soft); color: var(--accent); }` — not `background: #ffedef`.

## Brand & Hierarchy
- **Rule:** Sushi red (`btn-primary`, gradient) is for the **one** main action of a screen; `btn-tonal` where an action repeats per row; `btn-secondary` / `btn-ghost` otherwise. Focus rings are Sushi teal (`--focus-ring`), so a focused field never looks like an error. Fonts: `var(--font)` (DM Sans) and `var(--mono)`. Never Inter.

## Both Themes, Every Screen
- **Rule:** Every screen must look right in light and dark. `ThemeService` sets `<html data-theme>`; `index.html` applies the saved theme before boot to avoid a flash.

## Layout & Scrolling
- **Rule:** The shell is fixed-height: sidebar on `--chrome`, content in a rounded panel; only `.content` scrolls (one themed scrollbar). Never make `body` scroll inside the shell. Long cells use `td.fill` + `.cell-url`/`.truncate` instead of widening the table. Drawers and modals scroll in their body only. Do not use `position: sticky` on anything that can be taller than the viewport.
- **Example:** A long Base URL column: `<td class="fill"><a class="cell-url" [title]="url">…</a></td>`.

## Whitespace Between Inline Elements
- **Rule:** Angular removes whitespace-only text between elements. `</span> <span>` renders with **no** space. Use a gap (`.row`), a margin, or `&nbsp;`.

## Class Name Collisions
- **Rule:** Component styles apply to every element with that class inside the component, including global helpers. Do not name a component class `wrap`, `row`, `stack`, `grow`, `muted`, `block`… (it broke the dev-verify header once).

## States, Clean Architecture & 4-File Components
- **Rule:** Organize `src/app/` into `core/`, `domain/`, `infrastructure/`, and `presentation/`. Every component lives in its own folder with 4 files (`<name>.component.ts`, `.component.html`, `.component.scss`, `.component.spec.ts`) — never inline `template` or `styles` strings, never use static inline `style="..."`, and cover each component with a TestBed/Vitest `.spec.ts`. Every list/detail has loading (`app-skeleton`), empty (`app-empty-state`) and error (toast) states. Standalone components, `ChangeDetectionStrategy.OnPush`, signals, `inject()`. API calls go through `infrastructure/api/*` (and facade `api.service.ts`). Icon-only buttons get `aria-label`.
