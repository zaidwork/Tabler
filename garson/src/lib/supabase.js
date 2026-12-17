import { createClient } from '@supabase/supabase-js';

// Supabase configuration - Replace with your project credentials
const DEFAULT_URL = 'https://vexzurqeefkesndgpvyz.supabase.co';
const DEFAULT_KEY = 'eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6InZleHp1cnFlZWZrZXNuZGdwdnl6Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTQ1MzMwMjMsImV4cCI6MjExMDEwOTAyM30.z1iy8uPrJsjNqD8gtEv30brj_xwCgh4Jo9lHsH8Zff4';

const STORAGE_KEY_URL = 'omerta_supabase_url';
const STORAGE_KEY_KEY = 'omerta_supabase_key';

export function getSupabaseConfig() {
  let url = localStorage.getItem(STORAGE_KEY_URL);
  let key = localStorage.getItem(STORAGE_KEY_KEY);

  // Auto-migrate if pointing to old Olmerta project or unconfigured
  if (!url || url.includes('rktvzeuhwasnxnsvhqtj') || url.includes('YOUR-PROJECT')) {
    url = DEFAULT_URL;
    key = DEFAULT_KEY;
    try {
      localStorage.setItem(STORAGE_KEY_URL, DEFAULT_URL);
      localStorage.setItem(STORAGE_KEY_KEY, DEFAULT_KEY);
    } catch (e) {}
  }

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

// Fallback Default Tables (1 to 31)
export const DEFAULT_TABLES = Array.from({ length: 31 }, (_, i) => ({
  id: i + 1,
  number: i + 1,
  status: 'Available',
  current_order_id: null,
  occupied_since: null
}));

// Fallback Menu Categories & Products if offline
export const DEFAULT_CATEGORIES = [
  { id: 1, nameAr: "المشروبات الساخنة", icon: "☕" },
  { id: 2, nameAr: "روما بوبل", icon: "🧋" },
  { id: 3, nameAr: "المشروبات الباردة (آيس)", icon: "🧊" },
  { id: 4, nameAr: "ميلك شيك", icon: "🥤" },
  { id: 5, nameAr: "موهيتو وصودا", icon: "🍹" },
  { id: 6, nameAr: "سموذي", icon: "🍧" },
  { id: 7, nameAr: "كوكتيل", icon: "🍸" },
  { id: 8, nameAr: "حلويات باردة", icon: "🍰" },
  { id: 9, nameAr: "مخبوزات روما", icon: "🥐" },
  { id: 10, nameAr: "حلويات ساخنة", icon: "🧇" },
  { id: 11, nameAr: "أراجيل روما", icon: "💨" },
  { id: 12, nameAr: "سلطات روما الصحية", icon: "🥗" },
  { id: 13, nameAr: "مشروبات ثلاجة", icon: "🥫" },
  { id: 14, nameAr: "سندويشات روما", icon: "🥪" }
];

// Never hardcode plaintext staff PINs in client bundle; waiters sync live from Supabase omerta_menu
export const DEFAULT_WAITERS = [];
