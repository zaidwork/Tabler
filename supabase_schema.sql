-- ==============================================================================
-- ☕ OMERTA Cafe POS - Complete Supabase Cloud Realtime Database Schema
-- Run this entire script in your Supabase SQL Editor (https://supabase.com/dashboard)
-- ==============================================================================

-- 1. Enable UUID extension (if needed)
CREATE EXTENSION IF NOT EXISTS "uuid-ossp";

-- ==============================================================================
-- 2. CREATE TABLES
-- ==============================================================================

-- A. Tables State (حالة الطاولات اللحظية)
CREATE TABLE IF NOT EXISTS public.omerta_tables (
    id INT PRIMARY KEY,
    number INT NOT NULL,
    status TEXT NOT NULL DEFAULT 'Available', -- 'Available', 'Occupied'
    current_order_id INT,
    occupied_since TIMESTAMPTZ,
    updated_at TIMESTAMPTZ DEFAULT NOW()
);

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
    status TEXT NOT NULL DEFAULT 'Active', -- 'Active', 'Paid', 'Cancelled'
    created_at TIMESTAMPTZ DEFAULT NOW(),
    updated_at TIMESTAMPTZ DEFAULT NOW()
);

-- C. Menu Cache Table (المنيو والأصناف والجارسونات المتزامنة مع الكاشير)
CREATE TABLE IF NOT EXISTS public.omerta_menu (
    id INT PRIMARY KEY DEFAULT 1,
    categories_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    products_json JSONB NOT NULL DEFAULT '[]'::jsonb,
    waiters_json JSONB NOT NULL DEFAULT '[]'::jsonb, -- أسماء ورموز PIN للجارسونات
    out_of_stock_ids JSONB NOT NULL DEFAULT '[]'::jsonb, -- الأصناف غير المتوفرة اليوم
    updated_at TIMESTAMPTZ DEFAULT NOW()
);

-- Ensure waiters_json column exists if table was previously created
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
    created_at TIMESTAMPTZ DEFAULT NOW()
);

-- E. Notifications Table (الإشعارات والتنبيهات الفورية للكاشير والجارسون)
CREATE TABLE IF NOT EXISTS public.omerta_notifications (
    id BIGSERIAL PRIMARY KEY,
    type TEXT NOT NULL DEFAULT 'new_order', -- 'new_order', 'order_updated', 'kitchen_ready', 'call_waiter'
    table_number INT NOT NULL,
    waiter_name TEXT DEFAULT 'جارسون',
    message TEXT NOT NULL,
    is_read BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ DEFAULT NOW()
);

-- F. Audit Logs Table (سجل حركات الجارسونات والرقابة الإدارية)
CREATE TABLE IF NOT EXISTS public.omerta_audit_logs (
    id BIGSERIAL PRIMARY KEY,
    user_name TEXT NOT NULL,
    action TEXT NOT NULL,
    details TEXT,
    table_number INT,
    created_at TIMESTAMPTZ DEFAULT NOW()
);

-- ==============================================================================
-- 3. INDEXES FOR ULTRA-HIGH SPEED & PERFORMANCE
-- ==============================================================================
CREATE INDEX IF NOT EXISTS idx_omerta_tables_number ON public.omerta_tables(number);
CREATE INDEX IF NOT EXISTS idx_omerta_orders_table_id ON public.omerta_orders(table_id);
CREATE INDEX IF NOT EXISTS idx_omerta_orders_status ON public.omerta_orders(status);
CREATE INDEX IF NOT EXISTS idx_omerta_print_jobs_status ON public.omerta_print_jobs(status);
CREATE INDEX IF NOT EXISTS idx_omerta_notifications_is_read ON public.omerta_notifications(is_read);
CREATE INDEX IF NOT EXISTS idx_omerta_audit_logs_created ON public.omerta_audit_logs(created_at DESC);

-- ==============================================================================
-- 4. ROW LEVEL SECURITY (RLS) POLICIES (Full Access for POS & Waiters)
-- ==============================================================================
ALTER TABLE public.omerta_tables ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_orders ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_menu ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_print_jobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_notifications ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.omerta_audit_logs ENABLE ROW LEVEL SECURITY;

-- Allow anonymous public access with Anon Key
DROP POLICY IF EXISTS "Public access on omerta_tables" ON public.omerta_tables;
CREATE POLICY "Public access on omerta_tables" ON public.omerta_tables FOR ALL USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS "Public access on omerta_orders" ON public.omerta_orders;
CREATE POLICY "Public access on omerta_orders" ON public.omerta_orders FOR ALL USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS "Public access on omerta_menu" ON public.omerta_menu;
CREATE POLICY "Public access on omerta_menu" ON public.omerta_menu FOR ALL USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS "Public access on omerta_print_jobs" ON public.omerta_print_jobs;
CREATE POLICY "Public access on omerta_print_jobs" ON public.omerta_print_jobs FOR ALL USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS "Public access on omerta_notifications" ON public.omerta_notifications;
CREATE POLICY "Public access on omerta_notifications" ON public.omerta_notifications FOR ALL USING (true) WITH CHECK (true);

DROP POLICY IF EXISTS "Public access on omerta_audit_logs" ON public.omerta_audit_logs;
CREATE POLICY "Public access on omerta_audit_logs" ON public.omerta_audit_logs FOR ALL USING (true) WITH CHECK (true);

-- ==============================================================================
-- 5. ENABLE REALTIME BROADCASTING ON ALL RELEVANT TABLES
-- ==============================================================================
-- This allows WebSockets to instantly push updates to Cashier & Waiter apps
DO $$
BEGIN
    BEGIN
        ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_tables;
    EXCEPTION WHEN duplicate_object THEN NULL;
    END;
    BEGIN
        ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_orders;
    EXCEPTION WHEN duplicate_object THEN NULL;
    END;
    BEGIN
        ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_menu;
    EXCEPTION WHEN duplicate_object THEN NULL;
    END;
    BEGIN
        ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_print_jobs;
    EXCEPTION WHEN duplicate_object THEN NULL;
    END;
    BEGIN
        ALTER PUBLICATION supabase_realtime ADD TABLE public.omerta_notifications;
    EXCEPTION WHEN duplicate_object THEN NULL;
    END;
END $$;

-- ==============================================================================
-- 6. INITIAL SEED (Insert Default Row for Menu and Tables 1 to 20)
-- ==============================================================================
INSERT INTO public.omerta_menu (id, categories_json, products_json, out_of_stock_ids)
VALUES (1, '[]'::jsonb, '[]'::jsonb, '[]'::jsonb)
ON CONFLICT (id) DO NOTHING;

-- Seed default 20 tables
INSERT INTO public.omerta_tables (id, number, status)
VALUES 
    (1, 1, 'Available'),
    (2, 2, 'Available'),
    (3, 3, 'Available'),
    (4, 4, 'Available'),
    (5, 5, 'Available'),
    (6, 6, 'Available'),
    (7, 7, 'Available'),
    (8, 8, 'Available'),
    (9, 9, 'Available'),
    (10, 10, 'Available'),
    (11, 11, 'Available'),
    (12, 12, 'Available'),
    (13, 13, 'Available'),
    (14, 14, 'Available'),
    (15, 15, 'Available'),
    (16, 16, 'Available'),
    (17, 17, 'Available'),
    (18, 18, 'Available'),
    (19, 19, 'Available'),
    (20, 20, 'Available'),
    (21, 21, 'Available')
ON CONFLICT (id) DO NOTHING;

-- ==============================================================================
-- ✅ Schema created successfully! Ready for OMERTA Cafe POS & Garson.
-- ==============================================================================
