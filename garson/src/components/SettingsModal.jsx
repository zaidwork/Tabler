import React, { useState } from 'react';
import { X, Save, Database, Key, HelpCircle, CheckCircle2 } from 'lucide-react';
import { getSupabaseConfig, saveSupabaseConfig } from '../lib/supabase';
import { sounds } from '../lib/audio';

export default function SettingsModal({ onClose }) {
  const config = getSupabaseConfig();
  const [url, setUrl] = useState(config.url.includes('YOUR-PROJECT') ? '' : config.url);
  const [key, setKey] = useState(config.key.includes('YOUR-ANON') ? '' : config.key);
  const [saved, setSaved] = useState(false);

  const handleSave = () => {
    sounds.playSuccess();
    saveSupabaseConfig(url, key);
    setSaved(true);
    setTimeout(() => {
      onClose();
    }, 400);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/75 backdrop-blur-sm animate-fade-in">
      <div className="w-full max-w-md bg-[#1B0F06] border border-[#361E0D] rounded-3xl p-5 shadow-2xl">
        
        {/* Header */}
        <div className="flex items-center justify-between pb-3 border-b border-[#361E0D] mb-4">
          <div className="flex items-center gap-2">
            <div className="w-8 h-8 rounded-xl bg-[#D4A373] text-[#120A04] flex items-center justify-center font-bold">
              <Database className="w-4 h-4" />
            </div>
            <div>
              <h3 className="text-base font-black text-[#F5EBE0]">إعدادات الربط السحابي (Supabase)</h3>
              <span className="text-xs text-[#DDB892]">لربط الجارسون مع نظام الكاشير</span>
            </div>
          </div>
          <button
            onClick={() => {
              sounds.playTap();
              onClose();
            }}
            className="w-8 h-8 rounded-full bg-[#251408] border border-[#42250F] text-[#DDB892] flex items-center justify-center touch-active"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* Inputs */}
        <div className="space-y-4 mb-5">
          
          {/* Supabase URL */}
          <div>
            <label className="text-xs font-bold text-[#DDB892] block mb-1.5 flex items-center gap-1">
              <Database className="w-3.5 h-3.5 text-[#D4A373]" />
              <span>رابط مشروع سوبا بيس (Project URL):</span>
            </label>
            <input
              type="url"
              dir="ltr"
              value={url}
              onChange={(e) => setUrl(e.target.value)}
              placeholder="https://xyzcompany.supabase.co"
              className="w-full bg-[#251408] border border-[#42250F] rounded-xl py-2.5 px-3 text-xs text-[#F5EBE0] placeholder-[#DDB892]/30 focus:outline-none focus:border-[#D4A373]"
            />
          </div>

          {/* Supabase Anon Key */}
          <div>
            <label className="text-xs font-bold text-[#DDB892] block mb-1.5 flex items-center gap-1">
              <Key className="w-3.5 h-3.5 text-[#D4A373]" />
              <span>مفتاح الوصول العام (Anon Public Key):</span>
            </label>
            <textarea
              rows={3}
              dir="ltr"
              value={key}
              onChange={(e) => setKey(e.target.value)}
              placeholder="eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9..."
              className="w-full bg-[#251408] border border-[#42250F] rounded-xl py-2 px-3 text-xs text-[#F5EBE0] placeholder-[#DDB892]/30 focus:outline-none focus:border-[#D4A373] resize-none"
            />
          </div>

          {/* Help hint */}
          <div className="bg-[#251408] border border-[#42250F] rounded-2xl p-3 text-[11px] text-[#DDB892] flex items-start gap-2">
            <HelpCircle className="w-4 h-4 text-[#D4A373] shrink-0 mt-0.5" />
            <span>
              تجد هذه البيانات في لوحة تحكم Supabase تحت: <br />
              <b className="text-[#F5EBE0]">Project Settings ➔ API ➔ Project URL & Project API Keys</b>
            </span>
          </div>

        </div>

        {/* Save Button */}
        <button
          onClick={handleSave}
          className="w-full bg-[#D4A373] text-[#120A04] font-black py-3 px-4 rounded-2xl shadow-lg flex items-center justify-center gap-2 touch-active hover:bg-[#c99564]"
        >
          {saved ? <CheckCircle2 className="w-5 h-5 text-emerald-900" /> : <Save className="w-5 h-5" />}
          <span>{saved ? 'تم الحفظ وإعادة الاتصال!' : 'حفظ البيانات وتحديث الاتصال'}</span>
        </button>

      </div>
    </div>
  );
}
