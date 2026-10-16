import { createClient } from '@supabase/supabase-js';

// Supabase configuration - Replace with your project credentials
const DEFAULT_URL = 'https://YOUR-PROJECT.supabase.co';
const DEFAULT_KEY = 'YOUR_SUPABASE_ANON_KEY';

const STORAGE_KEY_URL = 'omerta_supabase_url';
const STORAGE_KEY_KEY = 'omerta_supabase_key';

export function getSupabaseConfig() {
  const url = localStorage.getItem(STORAGE_KEY_URL) || DEFAULT_URL;
  const key = localStorage.getItem(STORAGE_KEY_KEY) || DEFAULT_KEY;
  const isConfigured = Boolean(url && key && !url.includes('YOUR-PROJECT') && key !== 'YOUR_SUPABASE_ANON_KEY');
  return { url, key, isConfigured };
}

export function saveSupabaseConfig(url, key) {
  localStorage.setItem(STORAGE_KEY_URL, url.trim());
  localStorage.setItem(STORAGE_KEY_KEY, key.trim());
  window.location.reload();
}

let supabaseInstance = null;

export function getSupabase() {
  if (!supabaseInstance) {
    const { url, key } = getSupabaseConfig();
    try {
      supabaseInstance = createClient(url, key, {
        realtime: {
          params: {
            eventsPerSecond: 10
          }
        }
      });
    } catch (e) {
      console.warn('Supabase client init error:', e);
    }
  }
  return supabaseInstance;
}

// Fallback Default Tables (1 to 21)
export const DEFAULT_TABLES = Array.from({ length: 21 }, (_, i) => ({
  id: i + 1,
  number: i + 1,
  status: 'Available',
  current_order_id: null,
  occupied_since: null
}));

// Fallback Menu Categories & Products if offline
export const DEFAULT_CATEGORIES = [
  { id: 1, nameAr: "قهوة ساخنة", icon: "☕" },
  { id: 2, nameAr: "مشروبات باردة", icon: "🧊" },
  { id: 3, nameAr: "عصائر وموهيتو", icon: "🍹" },
  { id: 4, nameAr: "حلويات وكريب", icon: "🥞" },
  { id: 5, nameAr: "أراجيل ومعسل", icon: "💨" },
  { id: 6, nameAr: "ساندويشات ووجبات", icon: "🥪" }
];
