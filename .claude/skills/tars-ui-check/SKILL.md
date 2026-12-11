---
name: tars-ui-check
description: Hunt for UI glitches in TARS's Angular app in a real browser - overflow, broken scrollbars, wrapping tables, missing spaces, theme bugs, sticky panels, mobile layout. Use after any frontend change, or when the user asks to check, test or polish the UI.
argument-hint: <page or area, e.g. "tickets" or "all">
---

# tars-ui-check — browser glitch hunt

Learned while restyling TARS to Sushi: most glitches only show in the running app, at a real width, in both themes.

## When to use this skill
- After touching any component or `src/styles.scss`.
- Before saying a UI change is done.

## Instructions
1. **Run it.** API on `http://localhost:5055` (`dotnet run --project backend/Tars.Api`) and the UI (`npm start` in `frontend/tars-ui`, or the `tars-ui` entry in `.claude/launch.json` on port 4210). New files in `public/` need a dev-server restart.
2. **Pages:** `/projects`, `/teams`, `/modules` (with a project that has modules), `/tickets`, `/tickets/<code>` (scroll to the bottom), `/integration`, `/dev-verify/<code>`. Open one drawer (New project) and the confirm modal (cancel it — never confirm a delete).
3. **Sizes × themes:** 1366×820 and 375×812 (mobile preset); light and dark (`localStorage['tars.theme']`, or the moon/sun button).
4. **Measure, don't eyeball** (browser console):
   - Page overflow: `document.documentElement.scrollWidth - innerWidth` must be 0.
   - Tables: `.table-wrap` `scrollWidth` vs `clientWidth` — at 1366 they must fit; on mobile a horizontal scroll inside the card is fine.
   - Elements poking out: list elements whose `getBoundingClientRect().right > innerWidth`.
   - Console errors: none.
5. **Check list:**
   - Exactly one vertical scrollbar (the content panel), themed and slim; drawers/modals scroll only in their body.
   - Long URLs/emails truncate with a `title`, they do not widen tables (`td.fill`, `.cell-url`, `.truncate`).
   - Words not glued together (`</span> <span>` loses its space in Angular).
   - Cards in a grid row keep their footer at the bottom (`display:flex; flex-direction:column` + `flex:1` body).
   - Nothing `position: sticky` that is taller than the viewport.
   - Hidden off-canvas panels cast no shadow and are `visibility:hidden`.
   - Breadcrumb/toolbar on mobile: no orphan chevrons, primary action collapses to an icon.
   - Dark theme: no white boxes, readable pills, terminal stays dark.
6. **Fix** with tokens and existing helpers (`.row`, `.stack`, `.truncate`, `.nowrap`, `td.fill`), re-measure, then `npm run build`.

## Report
- Pages × sizes × themes checked, glitches found and fixed (file:line), anything not checked.
