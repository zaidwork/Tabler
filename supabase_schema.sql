-- ==============================================================================
-- ☕ ROMA Cafe POS v3.0 - Hardened Supabase Cloud Realtime Database Schema
-- Idempotent migration script: safe to run on both fresh and existing databases!
-- Run in Supabase SQL Editor for project: vexzurqeefkesndgpvyz
-- ==============================================================================

-- 1. Extensions (pgcrypto for server-side bcrypt/SHA-256 PIN verification)
CREATE EXTENSION IF NOT EXISTS "uuid-ossp" WITH SCHEMA extensions;
CREATE EXTENSION IF NOT EXISTS "pgcrypto" WITH SCHEMA extensions;

-- ==============================================================================
-- 2. CORE TABLES & SCHEMA HARDENING
-- ==============================================================================

-- A. Tables State (حالة الطاولات اللحظية)
CREATE TABLE IF NOT EXISTS public.omerta_tables (
    id INT PRIMARY KEY,
    number INT NOT NULL,
    status TEXT NOT NULL DEFAULT 'Available', -- 'Available', 'Occupied'
    current_order_id BIGINT,
    occupied_since TIMESTAMPTZ,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Upgrade existing current_order_id to BIGINT and add UNIQUE(number) + CHECK(status)
ALTER TABLE public.omerta_tables ALTER COLUMN current_order_id TYPE BIGINT;
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'uq_omerta_tables_number' AND conrelid = 'public.omerta_tables'::regclass
    ) THEN
        ALTER TABLE public.omerta_tables ADD CONSTRAINT uq_omerta_tables_number UNIQUE (number);
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'chk_omerta_tables_status' AND conrelid = 'public.omerta_tables'::regclass
    ) THEN
        ALTER TABLE public.omerta_tables ADD CONSTRAINT chk_omerta_tables_status CHECK (status IN ('Available', 'Occupied'));
    END IF;
END $$;

-- B. Orders Table (طلبات الطاولات الحية)
CREATE TABLE IF NOT EXISTS public.omerta_orders (
    id BIGSERIAL PRIMARY KEY,
    table_id INT NOT NULL,
    table_number INT NOT NULL,
    waiter_name TEXT DEFAULT 'كاشير',
    items_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    total_amount NUMERIC(10, 2) NOT NULL DEFAULT 0.00,
    discount NUMERIC(10, 2) NOT NULL DEFAULT 0.00,
    notes TEXT DEFAULT '',
    status TEXT NOT NULL DEFAULT 'Active', -- 'Active', 'Paid', 'Cancelled', 'Merged'
    version INT NOT NULL DEFAULT 1,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

ALTER TABLE public.omerta_orders ADD COLUMN IF NOT EXISTS version INT NOT NULL DEFAULT 1;
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'chk_omerta_orders_amounts' AND conrelid = 'public.omerta_orders'::regclass
    ) THEN
        ALTER TABLE public.omerta_orders ADD CONSTRAINT chk_omerta_orders_amounts CHECK (total_amount >= 0 AND discount >= 0);
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'chk_omerta_orders_status' AND conrelid = 'public.omerta_orders'::regclass
    ) THEN
        ALTER TABLE public.omerta_orders ADD CONSTRAINT chk_omerta_orders_status CHECK (status IN ('Active', 'Paid', 'Cancelled', 'Merged'));
    END IF;
END $$;

-- Deduplicate any legacy duplicate Active orders before creating unique partial index
WITH ranked_active AS (
    SELECT id, ROW_NUMBER() OVER (PARTITION BY table_number ORDER BY updated_at DESC, id DESC) AS rn
    FROM public.omerta_orders
    WHERE status = 'Active'
)
UPDATE public.omerta_orders
SET status = 'Cancelled', updated_at = NOW()
WHERE id IN (SELECT id FROM ranked_active WHERE rn > 1);

-- Clean up any leaked takeaway table_number <= 0 active rows
UPDATE public.omerta_orders
SET status = 'Paid', updated_at = NOW()
WHERE status = 'Active' AND table_number <= 0;

-- C. Menu Cache Table (المنيو والأصناف المتزامنة مع الكاشير)
CREATE TABLE IF NOT EXISTS public.omerta_menu (
    id INT PRIMARY KEY DEFAULT 1,
    categories_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    products_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    waiters_json JSONB NOT NULL DEFAULT '[]'::jsonb, -- Hashed PINs only (no plaintext PINs)
    out_of_stock_ids JSONB NOT NULL DEFAULT '[]'::jsonb,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

ALTER TABLE public.omerta_menu ADD COLUMN IF NOT EXISTS waiters_json JSONB NOT NULL DEFAULT '[]'::jsonb;

-- D. Print Jobs Table (أوامر توجيه الطباعة للمطبخ والبار والكاشير)
CREATE TABLE IF NOT EXISTS public.omerta_print_jobs (
    id BIGSERIAL PRIMARY KEY,
    target_printer TEXT NOT NULL DEFAULT 'all', -- 'kitchen', 'bar', 'cashier', 'all'
    table_number INT NOT NULL,
    waiter_name TEXT DEFAULT 'جارسون',
    items_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    notes TEXT DEFAULT '',
    status TEXT NOT NULL DEFAULT 'Pending', -- 'Pending', 'Printed', 'Failed'
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- E. Notifications Table (الإشعارات والتنبيهات الفورية للكاشير والجارسون)
CREATE TABLE IF NOT EXISTS public.omerta_notifications (
    id BIGSERIAL PRIMARY KEY,
    type TEXT NOT NULL DEFAULT 'new_order',
    table_number INT NOT NULL,
    waiter_name TEXT DEFAULT 'جارسون',
    message TEXT NOT NULL,
    is_read BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- F. Audit Logs Table (سجل حركات الجارسونات والرقابة الإدارية — Append-Only)
CREATE TABLE IF NOT EXISTS public.omerta_audit_logs (
    id BIGSERIAL PRIMARY KEY,
    user_name TEXT NOT NULL,
    action TEXT NOT NULL,
    details TEXT,
    table_number INT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- G. Server-Side PIN Rate-Limiting Table (locked behind SECURITY DEFINER RPC)
CREATE TABLE IF NOT EXISTS public.omerta_pin_attempts (
    client_key TEXT PRIMARY KEY,
    failed_count INT NOT NULL DEFAULT 0,
    locked_until TIMESTAMPTZ,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- ==============================================================================
-- 3. INDEXES & UNIQUENESS GUARANTEES
-- ==============================================================================
CREATE INDEX IF NOT EXISTS idx_omerta_tables_number ON public.omerta_tables(number);
CREATE INDEX IF NOT EXISTS idx_omerta_orders_table_status ON public.omerta_orders(table_number, status);
CREATE INDEX IF NOT EXISTS idx_omerta_orders_status_updated ON public.omerta_orders(status, updated_at DESC);
CREATE UNIQUE INDEX IF NOT EXISTS uq_omerta_orders_active_table ON public.omerta_orders(table_number) WHERE status = 'Active';
CREATE INDEX IF NOT EXISTS idx_omerta_print_jobs_status_created ON public.omerta_print_jobs(status, created_at ASC);
CREATE INDEX IF NOT EXISTS idx_omerta_notifications_unread_created ON public.omerta_notifications(is_read, created_at ASC);
CREATE INDEX IF NOT EXISTS idx_omerta_audit_logs_created ON public.omerta_audit_logs(created_at DESC);

-- ==============================================================================
-- 4. AUTOMATIC UPDATED_AT & VERSION BUMP TRIGGER
-- ==============================================================================
CREATE OR REPLACE FUNCTION public.roma_touch_updated_at()
RETURNS TRIGGER
LANGUAGE plpgsql
SET search_path = ''
AS $$
BEGIN
    NEW.updated_at = NOW();
    RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION public.roma_bump_order_version()
RETURNS TRIGGER
LANGUAGE plpgsql
SET search_path = ''
AS $$
BEGIN
    NEW.updated_at = NOW();
    NEW.version = COALESCE(OLD.version, 1) + 1;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_omerta_tables_updated_at ON public.omerta_tables;
CREATE TRIGGER trg_omerta_tables_updated_at
BEFORE UPDATE ON public.omerta_tables
FOR EACH ROW EXECUTE FUNCTION public.roma_touch_updated_at();

DROP TRIGGER IF EXISTS trg_omerta_orders_version ON public.omerta_orders;
CREATE TRIGGER trg_omerta_orders_version
BEFORE UPDATE ON public.omerta_orders
FOR EACH ROW EXECUTE FUNCTION public.roma_bump_order_version();

-- ==============================================================================
-- 5. SERVER-SIDE WAITER PIN VERIFICATION RPC (Rate-Limited, SECURITY DEFINER)
-- ==============================================================================
CREATE OR REPLACE FUNCTION public.verify_waiter_pin(p_pin TEXT, p_client_key TEXT DEFAULT 'default')
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = ''
AS $$
DECLARE
    v_norm_pin TEXT;
    v_pin_hash TEXT;
    v_attempt RECORD;
    v_match JSONB;
BEGIN
    v_norm_pin := TRIM(COALESCE(p_pin, ''));
    IF LENGTH(v_norm_pin) < 4 OR LENGTH(v_norm_pin) > 8 THEN
        RETURN jsonb_build_object('ok', false, 'error', 'INVALID_LENGTH');
    END IF;

    -- Rate limiting: lock for 60s after 5 consecutive failures
    SELECT * INTO v_attempt FROM public.omerta_pin_attempts WHERE client_key = COALESCE(NULLIF(p_client_key, ''), 'default');
    IF FOUND AND v_attempt.locked_until IS NOT NULL AND v_attempt.locked_until > NOW() THEN
        RETURN jsonb_build_object('ok', false, 'error', 'LOCKED', 'retry_after', EXTRACT(EPOCH FROM (v_attempt.locked_until - NOW()))::INT);
    END IF;

    v_pin_hash := encode(extensions.digest(convert_to('roma_pin_v1:' || v_norm_pin, 'UTF8'), 'sha256'::text), 'hex');

    SELECT elem INTO v_match
    FROM public.omerta_menu m,
         LATERAL jsonb_array_elements(m.waiters_json) AS elem
    WHERE m.id = 1
      AND (
          (elem ? 'pinHash' AND LOWER(elem->>'pinHash') = LOWER(v_pin_hash))
          OR (elem ? 'pin' AND elem->>'pin' = v_norm_pin)
      )
    LIMIT 1;

    IF v_match IS NOT NULL THEN
        DELETE FROM public.omerta_pin_attempts WHERE client_key = COALESCE(NULLIF(p_client_key, ''), 'default');
        RETURN jsonb_build_object(
            'ok', true,
            'waiter', jsonb_build_object(
                'id', (v_match->>'id')::INT,
                'name', v_match->>'name',
                'role', COALESCE(v_match->>'role', 'Waiter')
            )
        );
    END IF;

    INSERT INTO public.omerta_pin_attempts (client_key, failed_count, locked_until, updated_at)
    VALUES (COALESCE(NULLIF(p_client_key, ''), 'default'), 1, NULL, NOW())
    ON CONFLICT (client_key) DO UPDATE
    SET failed_count = public.omerta_pin_attempts.failed_count + 1,
        locked_until = CASE
            WHEN public.omerta_pin_attempts.failed_count + 1 >= 5 THEN NOW() + INTERVAL '60 seconds'
            ELSE NULL
        END,
        updated_at = NOW();

    RETURN jsonb_build_object('ok', false, 'error', 'INVALID_PIN');
END;
$$;

REVOKE ALL ON FUNCTION public.verify_waiter_pin(TEXT, TEXT) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.verify_waiter_pin(TEXT, TEXT) TO anon, authenticated;

-- ==============================================================================
-- 6. LEAST-PRIVILEGE ROW LEVEL SECURITY (RLS) POLICIES
-- ==============================================================================
ALTER TABLE public.omerta_tables ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_orders ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_menu ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_print_jobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_notifications ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_audit_logs ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_pin_attempts ENABLE ROW LEVEL SECURITY;

-- Drop legacy overly-broad policies
DROP POLICY IF EXISTS "Public access on omerta_tables" ON public.omerta_tables;
DROP POLICY IF EXISTS "Public access on omerta_orders" ON public.omerta_orders;
DROP POLICY IF EXISTS "Public access on omerta_menu" ON public.omerta_menu;
DROP POLICY IF EXISTS "Public access on omerta_print_jobs" ON public.omerta_print_jobs;
DROP POLICY IF EXISTS "Public access on omerta_notifications" ON public.omerta_notifications;
DROP POLICY IF EXISTS "Public access on omerta_audit_logs" ON public.omerta_audit_logs;

-- Tables: read, upsert, update (no accidental mass DELETE from anon)
DROP POLICY IF EXISTS "roma_tables_select" ON public.omerta_tables;
CREATE POLICY "roma_tables_select" ON public.omerta_tables FOR SELECT TO anon, authenticated USING (true);
DROP POLICY IF EXISTS "roma_tables_insert" ON public.omerta_tables;
CREATE POLICY "roma_tables_insert" ON public.omerta_tables FOR INSERT TO anon, authenticated WITH CHECK (number > 0);
DROP POLICY IF EXISTS "roma_tables_update" ON public.omerta_tables;
CREATE POLICY "roma_tables_update" ON public.omerta_tables FOR UPDATE TO anon, authenticated USING (true) WITH CHECK (number > 0);

-- Orders: read, insert, update (no hard DELETE — orders transition to Paid/Cancelled/Merged)
DROP POLICY IF EXISTS "roma_orders_select" ON public.omerta_orders;
CREATE POLICY "roma_orders_select" ON public.omerta_orders FOR SELECT TO anon, authenticated USING (true);
DROP POLICY IF EXISTS "roma_orders_insert" ON public.omerta_orders;
CREATE POLICY "roma_orders_insert" ON public.omerta_orders FOR INSERT TO anon, authenticated WITH CHECK (table_number > 0 AND total_amount >= 0 AND discount >= 0);
DROP POLICY IF EXISTS "roma_orders_update" ON public.omerta_orders;
CREATE POLICY "roma_orders_update" ON public.omerta_orders FOR UPDATE TO anon, authenticated USING (true) WITH CHECK (total_amount >= 0 AND discount >= 0);

-- Menu: read and update row 1 only (no DELETE)
DROP POLICY IF EXISTS "roma_menu_select" ON public.omerta_menu;
CREATE POLICY "roma_menu_select" ON public.omerta_menu FOR SELECT TO anon, authenticated USING (id = 1);
DROP POLICY IF EXISTS "roma_menu_update" ON public.omerta_menu;
CREATE POLICY "roma_menu_update" ON public.omerta_menu FOR UPDATE TO anon, authenticated USING (id = 1) WITH CHECK (id = 1);

-- Print Jobs: read, insert, update status (no DELETE)
DROP POLICY IF EXISTS "roma_print_jobs_select" ON public.omerta_print_jobs;
CREATE POLICY "roma_print_jobs_select" ON public.omerta_print_jobs FOR SELECT TO anon, authenticated USING (true);
DROP POLICY IF EXISTS "roma_print_jobs_insert" ON public.omerta_print_jobs;
CREATE POLICY "roma_print_jobs_insert" ON public.omerta_print_jobs FOR INSERT TO anon, authenticated WITH CHECK (table_number >= 0);
DROP POLICY IF EXISTS "roma_print_jobs_update" ON public.omerta_print_jobs;
CREATE POLICY "roma_print_jobs_update" ON public.omerta_print_jobs FOR UPDATE TO anon, authenticated USING (true) WITH CHECK (status IN ('Pending', 'Printed', 'Failed'));

-- Notifications: read, insert, update is_read (no DELETE)
DROP POLICY IF EXISTS "roma_notifications_select" ON public.omerta_notifications;
CREATE POLICY "roma_notifications_select" ON public.omerta_notifications FOR SELECT TO anon, authenticated USING (true);
DROP POLICY IF EXISTS "roma_notifications_insert" ON public.omerta_notifications;
CREATE POLICY "roma_notifications_insert" ON public.omerta_notifications FOR INSERT TO anon, authenticated WITH CHECK (true);
DROP POLICY IF EXISTS "roma_notifications_update" ON public.omerta_notifications;
CREATE POLICY "roma_notifications_update" ON public.omerta_notifications FOR UPDATE TO anon, authenticated USING (true) WITH CHECK (true);

-- Audit Logs: APPEND-ONLY (SELECT + INSERT only; tamper-resistant!)
DROP POLICY IF EXISTS "roma_audit_logs_select" ON public.omerta_audit_logs;
CREATE POLICY "roma_audit_logs_select" ON public.omerta_audit_logs FOR SELECT TO anon, authenticated USING (true);
DROP POLICY IF EXISTS "roma_audit_logs_insert" ON public.omerta_audit_logs;
CREATE POLICY "roma_audit_logs_insert" ON public.omerta_audit_logs FOR INSERT TO anon, authenticated WITH CHECK (true);

-- omerta_pin_attempts: NO anon/authenticated policies (accessible exclusively inside SECURITY DEFINER RPC)

-- ==============================================================================
-- 6B. UNIFIED MULTI-PC POS CLOUD SYNC DOMAINS (Strictly excludes users & PINs!)
-- ==============================================================================
CREATE TABLE IF NOT EXISTS public.roma_sync_domains (
    domain TEXT PRIMARY KEY,
    revision BIGINT NOT NULL DEFAULT 0,
    payload JSONB NOT NULL DEFAULT '{}'::jsonb,
    updated_by_device TEXT NOT NULL DEFAULT '',
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT chk_roma_sync_domain_name CHECK (
        domain IN ('menu', 'tables', 'inventory', 'shifts', 'orders', 'expenses', 'debts', 'audit_logs')
    ),
    CONSTRAINT chk_roma_sync_revision_nonneg CHECK (revision >= 0)
);

CREATE INDEX IF NOT EXISTS idx_roma_sync_domains_updated_at ON public.roma_sync_domains(updated_at DESC);

-- Atomic optimistic-concurrency RPC: prevents silent multi-PC overwrites and enforces domain allowlist
CREATE OR REPLACE FUNCTION public.push_pos_domain(
    p_domain TEXT,
    p_expected_rev BIGINT,
    p_device_id TEXT,
    p_payload JSONB
)
RETURNS JSONB
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = ''
AS $$
DECLARE
    v_current_rev BIGINT;
    v_new_rev BIGINT;
    v_clean_device TEXT;
BEGIN
    IF p_domain NOT IN ('menu', 'tables', 'inventory', 'shifts', 'orders', 'expenses', 'debts', 'audit_logs') THEN
        RETURN jsonb_build_object('ok', false, 'error', 'FORBIDDEN_DOMAIN');
    END IF;

    IF p_expected_rev IS NULL OR p_expected_rev < 0 OR p_payload IS NULL THEN
        RETURN jsonb_build_object('ok', false, 'error', 'INVALID_ARGUMENTS');
    END IF;

    v_clean_device := LEFT(TRIM(COALESCE(p_device_id, '')), 64);

    INSERT INTO public.roma_sync_domains (domain, revision, payload, updated_by_device, updated_at)
    VALUES (p_domain, 0, '{}'::jsonb, '', NOW())
    ON CONFLICT (domain) DO NOTHING;

    SELECT revision INTO v_current_rev
    FROM public.roma_sync_domains
    WHERE domain = p_domain
    FOR UPDATE;

    IF v_current_rev <> p_expected_rev THEN
        RETURN jsonb_build_object(
            'ok', false,
            'conflict', true,
            'current_revision', v_current_rev
        );
    END IF;

    v_new_rev := v_current_rev + 1;

    UPDATE public.roma_sync_domains
    SET revision = v_new_rev,
        payload = p_payload,
        updated_by_device = v_clean_device,
        updated_at = NOW()
    WHERE domain = p_domain;

    RETURN jsonb_build_object(
        'ok', true,
        'conflict', false,
        'revision', v_new_rev
    );
END;
$$;

REVOKE ALL ON FUNCTION public.push_pos_domain(TEXT, BIGINT, TEXT, JSONB) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.push_pos_domain(TEXT, BIGINT, TEXT, JSONB) TO anon, authenticated;

ALTER TABLE public.roma_sync_domains ENABLE ROW LEVEL SECURITY;

-- Read-only SELECT for POS clients; all mutations must pass through push_pos_domain RPC
DROP POLICY IF EXISTS "roma_sync_domains_select" ON public.roma_sync_domains;
CREATE POLICY "roma_sync_domains_select" ON public.roma_sync_domains FOR SELECT TO anon, authenticated USING (true);

-- ==============================================================================
-- 7. REALTIME PUBLICATION
-- ==============================================================================
DO $$
BEGIN
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_tables; EXCEPTION WHEN duplicate_object THEN NULL; END;
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_orders; EXCEPTION WHEN duplicate_object THEN NULL; END;
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_menu; EXCEPTION WHEN duplicate_object THEN NULL; END;
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_print_jobs; EXCEPTION WHEN duplicate_object THEN NULL; END;
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_notifications; EXCEPTION WHEN duplicate_object THEN NULL; END;
    BEGIN ALTER PUBLICATION supabase_realtime ADD TABLE public.roma_sync_domains; EXCEPTION WHEN duplicate_object THEN NULL; END;
END $$;

-- ==============================================================================
-- 8. INITIAL SEED (Idempotent)
-- ==============================================================================
INSERT INTO public.omerta_menu (id, categories_json, products_json, out_of_stock_ids)
VALUES (1, '[]'::jsonb, '[]'::jsonb, '[]'::jsonb)
ON CONFLICT (id) DO NOTHING;

INSERT INTO public.omerta_tables (id, number, status)
SELECT g, g, 'Available' FROM generate_series(1, 31) AS g
ON CONFLICT (id) DO NOTHING;

INSERT INTO public.roma_sync_domains (domain, revision, payload, updated_by_device)
VALUES
    ('menu', 0, '{}'::jsonb, ''),
    ('tables', 0, '{}'::jsonb, ''),
    ('inventory', 0, '{}'::jsonb, ''),
    ('shifts', 0, '{}'::jsonb, ''),
    ('orders', 0, '{}'::jsonb, ''),
    ('expenses', 0, '{}'::jsonb, ''),
    ('debts', 0, '{}'::jsonb, ''),
    ('audit_logs', 0, '{}'::jsonb, '')
ON CONFLICT (domain) DO NOTHING;

-- Reload PostgREST schema cache immediately so new tables & RPCs are live right away
NOTIFY pgrst, 'reload schema';
