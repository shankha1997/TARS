/* =====================================================================================
   TARS — Multi-Project AI Chatbot API Studio
   Supabase PostgreSQL + pgvector + Storage Schema (Idempotent, NO seed data)
   Target: PostgreSQL 17 on Supabase (extensions.vector / pgvector)
   ===================================================================================== */

-- 1. Extensions
CREATE SCHEMA IF NOT EXISTS extensions;
CREATE EXTENSION IF NOT EXISTS vector WITH SCHEMA extensions;
CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA extensions;

-- 2. Tables (lowercase snake_case, timezone-aware timestamps, indexed FKs)

CREATE TABLE IF NOT EXISTS public.ai_provider_settings (
    setting_id            integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    provider              text        NOT NULL CONSTRAINT uq_ai_provider_settings_provider UNIQUE DEFAULT 'Gemini',
    api_key_enc           text        NULL,
    api_key_last4         text        NULL,
    default_model         text        NOT NULL DEFAULT 'gemini-3.8-flash',
    default_analysis_mode text        NOT NULL DEFAULT 'Balanced',
    embedding_model       text        NOT NULL DEFAULT 'gemini-embedding-001',
    quota_tier            text        NOT NULL DEFAULT 'Free',
    model_limits_json     text        NULL,
    is_validated          boolean     NOT NULL DEFAULT false,
    last_validated_at     timestamptz NULL,
    updated_at            timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.projects (
    project_id              integer          GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    project_code            text             NOT NULL CONSTRAINT uq_projects_code UNIQUE,
    project_name            text             NOT NULL,
    description             text             NULL,
    project_api_key_hash    text             NOT NULL DEFAULT '',
    project_api_key_prefix  text             NOT NULL DEFAULT '',
    project_api_key_enc     text             NULL,
    default_model           text             NULL,
    default_analysis_mode   text             NOT NULL DEFAULT 'Balanced',
    strictness_threshold    double precision NOT NULL DEFAULT 0.55,
    include_visual_examples boolean          NOT NULL DEFAULT true,
    is_active               boolean          NOT NULL DEFAULT true,
    created_at              timestamptz      NOT NULL DEFAULT now(),
    updated_at              timestamptz      NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.project_modules (
    module_id      integer     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    project_id     integer     NOT NULL REFERENCES public.projects(project_id) ON DELETE CASCADE,
    module_name    text        NOT NULL,
    description    text        NULL,
    tags           text        NULL,
    route_pattern  text        NULL,
    brd_file_name  text        NULL,
    chunk_count    integer     NOT NULL DEFAULT 0,
    brd_page_count integer     NULL,
    brd_ocr_pages  integer     NULL,
    uploaded_at    timestamptz NULL
);

CREATE TABLE IF NOT EXISTS public.module_doc_chunks (
    chunk_id       integer                   GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    module_id      integer                   NOT NULL REFERENCES public.project_modules(module_id) ON DELETE CASCADE,
    chunk_index    integer                   NOT NULL,
    section_title  text                      NULL,
    chunk_text     text                      NOT NULL,
    start_page     integer                   NULL,
    end_page       integer                   NULL,
    document_name  text                      NULL,
    image_ids_json text                      NULL,
    gemini_vec     extensions.vector(768)    NULL,
    mock_vec       extensions.vector(256)    NULL,
    has_gemini     boolean                   NOT NULL DEFAULT false
);

CREATE TABLE IF NOT EXISTS public.module_doc_images (
    image_id       integer     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    module_id      integer     NOT NULL REFERENCES public.project_modules(module_id) ON DELETE CASCADE,
    document_name  text        NOT NULL,
    page_number    integer     NOT NULL,
    figure_order   integer     NOT NULL,
    section_title  text        NULL,
    section_family text        NULL,
    caption        text        NULL,
    content_type   text        NOT NULL,
    width          integer     NOT NULL,
    height         integer     NOT NULL,
    sha256         char(64)    NOT NULL,
    storage_bucket text        NOT NULL,
    storage_path   text        NOT NULL,
    size_bytes     bigint      NOT NULL DEFAULT 0,
    uploaded_at    timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.module_document_files (
    file_id        integer     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    module_id      integer     NOT NULL REFERENCES public.project_modules(module_id) ON DELETE CASCADE,
    file_name      text        NOT NULL,
    content_type   text        NOT NULL,
    size_bytes     bigint      NOT NULL,
    sha256         char(64)    NOT NULL,
    storage_bucket text        NOT NULL,
    storage_path   text        NOT NULL,
    uploaded_at    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_module_document_files_module_file UNIQUE (module_id, file_name)
);

CREATE TABLE IF NOT EXISTS public.brd_uploads (
    upload_id       integer     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    module_id       integer     NOT NULL REFERENCES public.project_modules(module_id) ON DELETE CASCADE,
    file_name       text        NOT NULL,
    file_size_bytes bigint      NULL,
    status          text        NOT NULL,
    error           text        NULL,
    page_count      integer     NULL,
    ocr_pages       integer     NULL,
    skipped_pages   integer     NULL,
    chunk_count     integer     NULL,
    embedding_mode  text        NULL,
    warnings_json   text        NULL,
    uploaded_at     timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.chat_sessions (
    session_id    uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id    integer     NOT NULL REFERENCES public.projects(project_id) ON DELETE CASCADE,
    module_id     integer     NULL REFERENCES public.project_modules(module_id) ON DELETE SET NULL,
    title         text        NOT NULL,
    source        text        NOT NULL DEFAULT 'Playground',
    model_used    text        NOT NULL,
    analysis_mode text        NOT NULL,
    message_count integer     NOT NULL DEFAULT 0,
    total_tokens  integer     NOT NULL DEFAULT 0,
    created_at    timestamptz NOT NULL DEFAULT now(),
    updated_at    timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.chat_messages (
    message_id     bigint           GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    session_id     uuid             NOT NULL REFERENCES public.chat_sessions(session_id) ON DELETE CASCADE,
    role           text             NOT NULL,
    content        text             NOT NULL,
    steps_json     text             NULL,
    images_json    text             NULL,
    sources_json   text             NULL,
    documents_json text             NULL,
    in_scope       boolean          NULL,
    reason         text             NULL,
    top_score      double precision NULL,
    model_used     text             NULL,
    analysis_mode  text             NULL,
    prompt_tokens  integer          NULL,
    output_tokens  integer          NULL,
    total_tokens   integer          NULL,
    latency_ms     integer          NULL,
    created_at     timestamptz      NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public.api_usage_logs (
    usage_id      bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    project_id    integer     NULL REFERENCES public.projects(project_id) ON DELETE SET NULL,
    session_id    uuid        NULL,
    operation     text        NOT NULL,
    model_id      text        NOT NULL,
    prompt_tokens integer     NOT NULL DEFAULT 0,
    output_tokens integer     NOT NULL DEFAULT 0,
    total_tokens  integer     NOT NULL DEFAULT 0,
    latency_ms    integer     NOT NULL DEFAULT 0,
    succeeded     boolean     NOT NULL DEFAULT true,
    http_status   integer     NOT NULL DEFAULT 200,
    error_code    text        NULL,
    created_at    timestamptz NOT NULL DEFAULT now()
);

-- 3. Relational & pgvector Indexes
CREATE INDEX IF NOT EXISTS ix_project_modules_project
    ON public.project_modules(project_id);

CREATE INDEX IF NOT EXISTS ix_module_doc_chunks_module
    ON public.module_doc_chunks(module_id);

CREATE INDEX IF NOT EXISTS ix_module_doc_chunks_document
    ON public.module_doc_chunks(module_id, document_name);

CREATE INDEX IF NOT EXISTS ix_module_doc_chunks_gemini_hnsw
    ON public.module_doc_chunks USING hnsw (gemini_vec extensions.vector_cosine_ops)
    WHERE gemini_vec IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_module_doc_chunks_mock_hnsw
    ON public.module_doc_chunks USING hnsw (mock_vec extensions.vector_cosine_ops)
    WHERE mock_vec IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_module_doc_images_module_doc
    ON public.module_doc_images(module_id, document_name, page_number, figure_order);

CREATE INDEX IF NOT EXISTS ix_module_doc_images_family
    ON public.module_doc_images(module_id, document_name, section_family);

CREATE INDEX IF NOT EXISTS ix_module_document_files_module
    ON public.module_document_files(module_id);

CREATE INDEX IF NOT EXISTS ix_brd_uploads_module
    ON public.brd_uploads(module_id, uploaded_at DESC);

CREATE INDEX IF NOT EXISTS ix_chat_sessions_project_updated
    ON public.chat_sessions(project_id, updated_at DESC);

CREATE INDEX IF NOT EXISTS ix_chat_sessions_module
    ON public.chat_sessions(module_id)
    WHERE module_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_chat_messages_session
    ON public.chat_messages(session_id, created_at ASC, message_id ASC);

CREATE INDEX IF NOT EXISTS ix_chat_messages_created
    ON public.chat_messages(created_at)
    INCLUDE (session_id, role);

CREATE INDEX IF NOT EXISTS ix_api_usage_logs_created_model
    ON public.api_usage_logs(created_at DESC, model_id);

CREATE INDEX IF NOT EXISTS ix_api_usage_logs_project_created
    ON public.api_usage_logs(project_id, created_at DESC)
    WHERE project_id IS NOT NULL;

-- 4. Row-Level Security (backend connects via postgres role / service secret; block anon & authenticated Data API)
ALTER TABLE public.ai_provider_settings  ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.projects              ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.project_modules       ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.module_doc_chunks     ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.module_doc_images     ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.module_document_files ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.brd_uploads           ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.chat_sessions         ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.chat_messages         ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.api_usage_logs        ENABLE ROW LEVEL SECURITY;

-- Only TARS objects: a project shared with another app must keep that app's grants.
DO $$
DECLARE
    t text;
    s text;
BEGIN
    FOREACH t IN ARRAY ARRAY[
        'ai_provider_settings', 'projects', 'project_modules', 'module_doc_chunks', 'module_doc_images',
        'module_document_files', 'brd_uploads', 'chat_sessions', 'chat_messages', 'api_usage_logs']
    LOOP
        EXECUTE format('REVOKE ALL ON TABLE public.%I FROM anon, authenticated', t);
        FOR s IN
            SELECT d.objid::regclass::text
            FROM pg_depend d
            JOIN pg_class c ON c.oid = d.objid AND c.relkind = 'S'
            WHERE d.refobjid = format('public.%I', t)::regclass
        LOOP
            EXECUTE format('REVOKE ALL ON SEQUENCE %s FROM anon, authenticated', s);
        END LOOP;
    END LOOP;
END $$;

-- 5. Private Supabase Storage Buckets
INSERT INTO storage.buckets (id, name, public, file_size_limit)
VALUES
    ('tars-files',  'tars-files',  false, 31457280),
    ('tars-images', 'tars-images', false, 15728640)
ON CONFLICT (id) DO UPDATE
SET public = EXCLUDED.public,
    file_size_limit = EXCLUDED.file_size_limit;
