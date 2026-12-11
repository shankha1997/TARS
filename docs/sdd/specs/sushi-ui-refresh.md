# Spec: TARS identity & Sushi UI refresh

**Status:** Done · **Owner:** product owner · **Date:** 2026-11-28

## 1. Problem
The app was called "Support Agent", used a generic slate admin theme, and had layout glitches: sideways-scrolling tables, a hidden Actions card, inconsistent native scrollbars, mobile artefacts.

## 2. Users & scenarios
- As a support admin, I want a recognisable product (TARS) with a consistent look shared with Neemo, in light or dark, so the tool feels finished and easy to scan.

## 3. Acceptance criteria
- **AC-1** Every page shows the TARS logo and name; browser tab titles end with "· TARS"; favicon is the TARS mark. ✅
- **AC-2** All colours come from Sushi-based tokens; no raw colours in components (enforced by `validate-edited.mjs`). ✅
- **AC-3** A theme toggle switches light/dark instantly, survives reload, and dark users see no white flash. ✅
- **AC-4** At 1366×820 no table scrolls sideways on Projects or Tickets; at 375×812 there is no page-level horizontal scroll. ✅
- **AC-5** One slim themed vertical scrollbar per view (content panel); drawers/modals scroll only in their body. ✅
- **AC-6** The ticket detail Actions card is reachable by normal scrolling. ✅
- **AC-7** `npm run build` passes. ✅

## 4–6. Lifecycle / API / Data
None.

## 7. UI
Shell, sidebar, top bar, all pages (style only). Primary button = Sushi red gradient.

## 8–9. Emails, AI, security
Email sender display name → "TARS · Support & QA". No AI or security changes.

## 10. Out of scope
Folder/namespace rename, email template restyle (tracked in TASKS.md).

## 12. Verification
Browser checks per `tars-ui-check` at 1366/375 × light/dark; overflow measured via `scrollWidth`; build output.
