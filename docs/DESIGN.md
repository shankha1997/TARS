# DESIGN.md — TARS design system ("Nebula Glass")

Source of truth in code: `frontend/tars-ui/src/styles.scss`. Replaced Aurora on 2026-12-15 (owner: "make something modern"; chose Nebula Glass over Mono Pro and Neo-Brutal).

## Idea
A dark-first premium studio: translucent **glass** panels float over a slowly drifting **nebula** (blurred cyan / violet / pink mesh) and a faint dot grid. A neon cyan → violet → pink gradient marks the brand. Navigation is a slim **glass icon rail** that expands on hover; the top bar is a floating **command bar** with a Ctrl/⌘ + K palette. The dashboard is a **bento** grid. Light theme ("Pearl") is frosted white glass over a pastel mesh.

## Colour tokens
| Token | Use |
|---|---|
| `--chrome` | Window background under the nebula |
| `--surface` / `--canvas` / `--subtle` / `--subtle-2` | Translucent glass: cards, inputs, wells |
| `--surface-solid` / `--surface-raised` | Opaque: drawers, modals, palette, native `<option>`s, toasts |
| `--border` / `--border-hover` / `--border-strong` | Hairlines (white or ink at low alpha) |
| `--ink` … `--ink-4` | Text hierarchy |
| `--accent` (cyan), `--accent-2` (violet), `--accent-soft/-softer/-border/-glow` | Brand, tonal buttons, glows |
| `--accent-gradient` (+ `-hover`, `-soft`) | `btn-primary`, active rail icon, active tab, switches, step numbers, chart bars |
| `--text-gradient` + `.gradient-text` / `.glow-num` | Page-title accent word, wordmark |
| `--violet` `--blue` `--pink` `--teal` `--amber` `--green` (+ `-soft`) | Categorical tones |
| `--focus` / `--focus-ring` | Fuchsia focus ring (never the brand cyan or red) |
| `--success` `--warning` `--danger` `--info` `--neutral` (+ `-bg/-dot/-border`) | Status pills, callouts, toasts, deltas |
| `--mesh-a/-b/-c`, `--grid-dot` | Nebula backdrop (shell `::before` / `::after`) |
| `--glass`, `--glass-blur` | Rail, command bar, sticky playground header |
| `--hero-bg` / `--hero-orb` | Page hero (`.page-intro`), onboarding panel, brand marks |
| `--chart-grid` | Chart gridlines |

## Glass rule
`backdrop-filter` and `transform` only on the rail, the top bar and overlays. Never on `.panel`, `.content` or `.card`: drawers and modals are `position: fixed` inside page markup and would be trapped. Cards get their glass look from translucent `--surface` over the blurred nebula instead.

## Tones
`.tone-1`…`.tone-6` set `--tone` / `--tone-soft`; children of `.tone-cycle` and `.stat-grid` cycle through them. Used by `.icon-tile`, stat stripes and glows, project emblems and rail icons.

## Type
DM Sans (UI) · Sora (`--font-display`: headings, KPI numbers, wordmark) · JetBrains Mono (codes, routes, chart axes). Page title 30/700, KPI value 30/800 (22 on mobile), card title 14.5/600, body 14/1.55. Never Inter.

## Shape, depth, motion
Radius 8 / 12 / 18 / 24 px (`--r-xs…--r-lg`), pills 999 px. Shadows carry a 1 px inner top highlight (glass edge). Nebula drifts over 28 s; cards lift 2–3 px on hover; rail widens in 240 ms. All motion off under `prefers-reduced-motion`.

## Layout
- **Rail:** 76 px, absolutely positioned, widens to 250 px on hover or keyboard focus (`:has(:focus-visible)`) as an overlay, so the page never shifts. Collapsed it shows icon tiles, corner count badges and a status dot. At ≤ 1024 px it becomes the slide-in drawer, always expanded.
- **Command bar:** floating glass, breadcrumb + search pill (opens the palette) + model status + theme + the page's primary action.
- **Command palette:** `layout/command-palette`, Ctrl/⌘ + K, arrows, Enter, Esc; pages and global actions.
- Only `.content` scrolls. Page max width 1380 px. Breakpoints: 1240 (status chip hides), 1180 (bento stacks), 1024 (rail → drawer), 900 (grids stack), 860 (search pill → icon), 600 (KPIs 2-up), 560 (primary action → icon).

## Components
Buttons: `btn-primary` (brand gradient + glow, the main action of a screen) · `btn-tonal` · `btn-secondary` (glass) · `btn-ghost` · `btn-danger` / `btn-danger-solid`. Also `.page-intro`, `.stat`, `.card` (+ `.lift`), `.icon-tile`, `.kbd`, `.table`, `.pill`, `.code-chip`, `.tabs`/`.tab` (active = gradient pill), `.callout`, `.drawer`, `.modal`, `.terminal`, `.empty-state`, `.skeleton`, `.toast`, chat bubbles.

## Charts (Analytics)
Inline SVG only (no chart library): area + gradient line with hover dots, stacked bars, donut, histogram, weekday × hour heatmap, horizontal share bars. Colours from tokens via CSS classes (`stop-color`, `fill`, `stroke`).
