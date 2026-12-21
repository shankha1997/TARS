# Spec: Knowledge Base bulk delete

**Status:** Done · **Owner:** shankha1997 · **Date:** 2026-12-15

## 1. Problem
Clearing a project's knowledge (e.g. 20 HRMS SOPs) means 20 trash clicks and 20 confirms.

## 2. Users & scenarios
- As an admin, I want to select all (or some) indexed documents and delete them in one go so that re-indexing a project from scratch is quick.

## 3. Acceptance criteria
- **AC-1** Given a project with documents, the Indexed Documents header shows a "Select all" checkbox and each row a checkbox.
- **AC-2** Ticking some but not all rows shows "Select all" as indeterminate; ticking "Select all" ticks every row; ticking it again clears them.
- **AC-3** With ≥ 1 row ticked, a "Delete selected (N)" button appears; it asks one danger confirm naming N, total chunks and visuals.
- **AC-4** On confirm each document is removed (DB rows, pgvector, Storage); one toast reports success, or "Removed X of N" listing failures, which stay ticked.
- **AC-5** Switching project clears the selection.
- **AC-6** (2026-12-22) A "Delete all" button shows while the project has documents and not every row is ticked. It ticks every row and runs the AC-3/AC-4 flow; cancelling the confirm restores the previous selection.

## 4. Ticket lifecycle impact
None.

## 5. API contract changes
None. Reuses `DELETE /api/projects/{id}/documents?fileName=` once per selected file, sequentially.

## 6. Data changes
None.

## 7. UI
`/knowledge` Indexed Documents card. `btn-danger` for the bulk action (not the screen's main action). Header wraps at 375px. Light + dark.

## 8. Emails & AI
None.
