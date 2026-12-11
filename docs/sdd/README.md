# Spec-Driven Development (SDD) in TARS

The spec is the source of truth; code implements it. Nothing changes behaviour without a spec the owner approved.

```
idea ──► spec (specs/<feature>.md) ──► contract (API.md) ──► plan (TASKS.md) ──► code ──► verify ──► review ──► record
          what & why, acceptance       routes, shapes,         files, steps,       small     build +    people +    CHANGELOG,
          criteria, states, emails     status codes            checks              steps     browser    subagents   DECISIONS
```

| File | Purpose | Updated when |
|---|---|---|
| [SPEC.md](SPEC.md) | Product spec: users, capabilities, rules, non-goals, quality bar | A capability is added or removed |
| [API.md](API.md) | REST contract between UI, HRMS widget, emails and the API | Before any endpoint change |
| [PLAN.md](PLAN.md) | Phases and roadmap | A phase starts or ends |
| [TASKS.md](TASKS.md) | Checklist; tick only after checks pass | Every task |
| [DECISIONS.md](DECISIONS.md) | Judgment calls (date, question, decision, reason) | Whenever the spec has a gap |
| [CHANGELOG.md](CHANGELOG.md) | What changed, newest first | Every change |
| [specs/](specs/) | One file per feature, from [`_TEMPLATE.md`](specs/_TEMPLATE.md) | Before building a feature |

How to run it with Claude Code: `/tars-feature <feature>` (skill in `.claude/skills/tars-feature`). The skill writes the spec, stops for approval, updates the contract, plans, builds, verifies and records.

Related: the ticket state machine and AI touchpoints are in [../FLOW_AND_UX_PLAN.md](../FLOW_AND_UX_PLAN.md); the AI-driven way of working (who does what, prompts, review) is in [../add/](../add/).
