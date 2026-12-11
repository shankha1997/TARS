# DESIGN.md — TARS design system (Sushi)

TARS uses **Zomato's Sushi** design language, the same token set as Neemo (`D:\DevelopmentController\src\renderer\styles\tokens.css`). Source of truth in code: `frontend/tars-ui/src/styles.scss`.

## Brand
- **Logo:** a Sushi-red speech bubble (support conversation) with a bold "T" and an AI spark beside the stem. Files: `docs/brand/tars-logo.svg`, `docs/brand/tars-wordmark.svg`, app copies in `frontend/tars-ui/public/`.
- **Name:** "TARS". Tagline: "AI support · BRD triage · QA".
- Clear space around the mark ≥ 25% of its width; never recolour the bubble outside the red ramp; on dark backgrounds use it as is.

## Colour (semantic tokens → Sushi primitives)
| Token | Light | Dark | Use |
|---|---|---|---|
| `--chrome` | `#f3f3f3` | `#0e0e0e` | Window behind the sidebar |
| `--canvas` | `#fafafa` | `#151515` | Content panel |
| `--surface` | `#ffffff` | `#1c1c1c` | Cards, drawers, inputs |
| `--ink` / `--ink-2` / `--ink-3` | `#1c1c1c` / `#4f4f4f` / `#727272` | `#f4f4f4` / `#b5b5b5` / `#868686` | Text hierarchy |
| `--accent` | Sushi red `#e23744` | `#ef4f5f` | Brand, primary action, active nav icon |
| `--accent-soft` | red 9% | red 16% | Tonal buttons, avatars, active badges |
| `--focus` | teal `#119199` | `#12a2ab` | Focus rings (never red) |
| `--success` / `--warning` / `--danger` / `--info` | Sushi green / yellow / red-700 / blue | lighter ramps | Status pills, callouts |

Status mapping (pills): success = Closed, Passed, Expected behaviour · warning = Awaiting fix, Pending confirm, Needs info · danger = Escalated, Failed, Error, Bug · info = New, Analyzing, Reproducing, Retesting, Read-only · neutral = Change request, Write/destructive, Won't fix.

## Type
DM Sans 400/500/600/700 for UI; JetBrains Mono for codes, routes, URLs, cURL, HTTP status. Page title 22/700, card title 14/600, body 14/1.5, small 12.5, labels 11 uppercase +0.07em.

## Shape, depth, motion
Radius 6 / 8 / 12 / 16 px (`--r-xs…--r-lg`), pills 999 px. Shadows `--shadow-card`, `--shadow-pop`, `--shadow-overlay` (stronger in dark). Motion 150 / 250 ms on Sushi's `cubic-bezier(0.4, 0, 0.2, 1)`; drawers use `--ease-out`. All motion off under `prefers-reduced-motion`.

## Components
Buttons: `btn-primary` (red gradient, one per screen) · `btn-tonal` (soft red, repeated actions) · `btn-secondary` · `btn-ghost` · `btn-danger` / `btn-danger-solid` · sizes `btn-sm`, `btn-icon`. Also `.card`, `.table` (+ `td.fill`, `.cell-url`), `.pill`, `.code-chip`, `.tabs`/`.tab`, `.callout`, `.kv`, `.stat`, `.drawer`, `.modal`, `.terminal` (always dark), `.empty-state`, `.skeleton`, `.toast`.

## Layout
Sidebar 248 px on `--chrome`; content panel with 8 px gap, 16 px radius, 1 px border; top bar 60 px, frosted. Page max width 1320 px, padding 28/32 (20/16 on mobile). Breakpoints: 1180 (detail rail stacks), 1024 (sidebar becomes a drawer), 900 (grids stack), 640, 560 (top-bar action becomes icon-only).

## Scrollbars
One style everywhere: 10 px track, 4 px rounded thumb (`--scrollbar`, hover `--scrollbar-hover`), transparent track; Firefox `scrollbar-width: thin`. Only the content panel scrolls the page; drawers/modals scroll in their body; tab strips scroll without a visible bar.
