# TARS UI (Angular 22)

The admin and support app for TARS. Standalone components, signals, zoneless change detection, Sushi design system (light + dark).

```powershell
npm install
npm start          # http://localhost:4200  (API expected at http://localhost:5055)
npm run build      # production build -> dist/tars-ui
```

- Design tokens and shared component styles: `src/styles.scss` (see `../../docs/DESIGN.md`).
- Theme: `src/app/core/theme.service.ts`; no-flash script in `src/index.html`.
- App frame: `src/app/shared/layout/` (only the content panel scrolls).
- API client: `src/app/core/api.service.ts`; types in `core/models.ts`.
- Conventions for AI-assisted work: `../../CLAUDE.md` and `../../.claude/rules/03-frontend-style.md`.
