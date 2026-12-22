# DESIGN.md: TARS design system ("Clay Lab")

Source of truth in code: `frontend/tars-ui/src/styles.scss`. Replaced Nebula Glass on 2026-12-22 (owner: claymorphism, slight gradients of basic colours, strong dark mode, scientific and 3D, animated illustrations).

## Idea
Moulded clay on a lab bench. Surfaces are opaque and lit from the top left: raised things catch light on that edge and cast a soft shadow, wells and fields are pressed in. The bench is faint graph paper with weak pools of coloured light. The mascot is an atom: a clay robot nucleus with Gemini, Supabase and ElevenLabs as its electrons.

## Tokens
| Token | Use |
|---|---|
| `--chrome`, `--mesh-a/-b/-c`, `--grid-line` | Bench background (shell `:host`) |
| `--clay-face` | Fill of cards, rail, command bar, hero |
| `--surface`, `--surface-raised`, `--surface-solid` | Flat fills: small buttons, toasts, drawers, modals |
| `--canvas` | Fill of pressed-in things: inputs, tabs, wells, meters |
| `--clay`, `--clay-sm`, `--clay-pop` | Raised, small raised, floating/hover |
| `--clay-in` | Pressed in; pair with `--canvas` |
| `--clay-color` | Raised coloured pieces: primary button, icon tiles |
| `--face-blue/-red/-yellow/-green/-violet/-teal` | One hue each, slightly graded. White on top (`--ink-on-face`), dark on yellow (`--ink-on-yellow`) |
| `--blue-hi/-mid/-lo` (also red, yellow, green), `--clay-hi/-mid/-lo` | Light, body and shade of illustration balls |
| `--accent` (blue), `--accent-gradient`, `--text-gradient` | Links, the main action, title accent |
| `--focus-ring` | Yellow, so focus never looks like an error or a selection |
| `--logo-tile` | Light tile behind the logo, whose artwork is dark |

Status, border, ink, terminal and chart tokens keep the names they had before.

## Rules
- Raised or pressed, never both. No borders on raised clay; inputs keep a hairline so the field is findable.
- One `btn-primary` per screen. Icon tiles use `--tone-face` / `--tone-ink` from `.tone-1…6`, `.tone-cycle`, `.stat-grid`.
- No blur. No `transform` or `backdrop-filter` on `.panel`, `.content` or `.card`: drawers and modals are `position: fixed` inside them and would be trapped.
- Text on every surface keeps its contrast in both themes; colour alone never carries a status.

## Illustrations
- `app-clay-art name="…"`: `gemini`, `database`, `voice`, `stream`, `docs`, `chart`, `history`, `gears`. Inline SVG; fills come from the radial gradients defined once in `app.component.html` (`url(#clay-blue)` and so on). First child of `.page-intro` floats right.
- `app-atom-agent`: CSS 3D (`preserve-3d`), sized with `font-size`; `[talking]` moves the mouth. Used on Setup, Command Center, Playground and in the answer player when there is no screenshot.
- Both are decorative (`aria-hidden`). Motion animates only `transform`, and stops under `prefers-reduced-motion`.

## Type, shape, density
DM Sans (UI), Sora (`--font-display`: headings, KPI numbers), JetBrains Mono (code). Never Inter. Radii 8 / 11.2 / 17.6 / 24 px (`--r-xs…--r-lg`), pills full. All sizes are at 80 % density (`UI_SCALE` 0.8 for sizes set in code).

## Layout
Rail 60.8 px, widening to 200 px on hover or keyboard focus as an overlay; drawer at ≤ 819 px. Command bar with search (Ctrl/⌘ + K). Only `.content` scrolls. Page width 1104 px.

## Charts (Analytics)
Inline SVG only, colours from tokens through CSS classes.
