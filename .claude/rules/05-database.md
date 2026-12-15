---
paths:
  - "database/**"
  - "backend/**/Persistence/**"
---

# Database Rules (Supabase PostgreSQL + pgvector)

## Idempotent Schema Script
- **Rule:** `database/supabase/001_schema.sql` must stay safe to re-run on PostgreSQL (`CREATE TABLE IF NOT EXISTS`, `CREATE INDEX IF NOT EXISTS`, `ON CONFLICT DO UPDATE` for Storage buckets). Never seed demo rows in the schema script.

## Lowercase Snake-Case & RLS
- **Rule:** Use unquoted lowercase `snake_case` table and column names, `timestamptz` for timestamps, `extensions.vector` for `pgvector`, and index every foreign key column. Enable RLS on every `public` table and revoke `anon`/`authenticated` Data API privileges unless an explicit policy is designed.

## Secrets in Columns
- **Rule:** `public.ai_provider_settings.api_key_enc` and `public.projects(project_api_key_enc, project_api_key_hash)` store encrypted/hashed secrets. Never expose them in list/summary queries or client DTOs.
