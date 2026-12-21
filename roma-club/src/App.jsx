import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Gift,
  Bell,
  History,
  CreditCard,
  LogOut,
  RefreshCw,
  Sparkles,
  Coffee,
  CheckCircle2,
  Clock,
} from 'lucide-react';
import AuthScreen from './components/AuthScreen';
import BarcodeCard from './components/BarcodeCard';
import PushBanner from './components/PushBanner';
import {
  fetchCustomerPortal,
  getSavedToken,
  logoutCustomer,
  markNotificationsRead,
  saveToken,
} from './lib/supabase';
import { computeProgress, formatRewardBadge } from './lib/loyaltyHelpers';

const PORTAL_CACHE_KEY = 'roma_club_portal_cache_v1';

function readCachedPortal() {
  try {
    const raw = localStorage.getItem(PORTAL_CACHE_KEY);
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

function writeCachedPortal(data) {
  try {
    if (data) localStorage.setItem(PORTAL_CACHE_KEY, JSON.stringify(data));
    else localStorage.removeItem(PORTAL_CACHE_KEY);
  } catch {
    // ignore storage limits
  }
}

export default function App() {
  const [token, setToken] = useState(() => getSavedToken());
  const [portal, setPortal] = useState(() => (getSavedToken() ? readCachedPortal() : null));
  const [loading, setLoading] = useState(() => Boolean(getSavedToken()) && !readCachedPortal());
  const [refreshing, setRefreshing] = useState(false);
  const [activeTab, setActiveTab] = useState('card'); // 'card' | 'rewards' | 'notifs' | 'history'

  const loadPortal = useCallback(async (activeToken, silent = false) => {
    if (!activeToken) return;
    if (!silent) setLoading(true);
    else setRefreshing(true);

    try {
      const res = await fetchCustomerPortal(activeToken);
      if (!res?.ok) {
        saveToken('');
        writeCachedPortal(null);
        setToken('');
        setPortal(null);
        return;
      }
      setPortal(res);
      writeCachedPortal(res);
    } catch {
      // Keep last cached portal state so barcode works 100% offline in the cafe!
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    if (token) {
      loadPortal(token, Boolean(readCachedPortal()));
    }
  }, [token, loadPortal]);

  // Periodic light refresh every 20s + instant refresh when push arrives or app returns to foreground
  useEffect(() => {
    if (!token) return;
    const id = setInterval(() => loadPortal(token, true), 20000);
    const onVisible = () => {
      if (document.visibilityState === 'visible') loadPortal(token, true);
    };
    const onSwMessage = (ev) => {
      if (ev?.data?.type === 'ROMA_PUSH_RECEIVED') loadPortal(token, true);
    };
    document.addEventListener('visibilitychange', onVisible);
    navigator.serviceWorker?.addEventListener('message', onSwMessage);
    return () => {
      clearInterval(id);
      document.removeEventListener('visibilitychange', onVisible);
      navigator.serviceWorker?.removeEventListener('message', onSwMessage);
    };
  }, [token, loadPortal]);

  const handleAuthenticated = (newToken, customer) => {
    saveToken(newToken);
    setToken(newToken);
    const initial = { ok: true, customer, settings: {}, rewards: [], transactions: [], notifications: [] };
    setPortal((prev) => prev || initial);
    writeCachedPortal(initial);
  };

  const handleLogout = async () => {
    const oldToken = token;
    saveToken('');
    writeCachedPortal(null);
    setToken('');
    setPortal(null);
    if (oldToken) await logoutCustomer(oldToken);
  };

  const progress = useMemo(
    () => computeProgress(portal?.customer, portal?.settings),
    [portal]
  );

  const availableRewards = useMemo(
    () => (portal?.rewards || []).filter((r) => r.status === 'Available'),
    [portal]
  );

  const unreadCount = useMemo(
    () => (portal?.notifications || []).filter((n) => n.customer_id && !n.is_read).length,
    [portal]
  );

  const openNotificationsTab = () => {
    setActiveTab('notifs');
    if (unreadCount > 0 && token) {
      markNotificationsRead(token);
      setPortal((prev) =>
        prev
          ? {
              ...prev,
              notifications: (prev.notifications || []).map((n) => ({ ...n, is_read: true })),
            }
          : prev
      );
    }
  };

  if (!token) {
    return <AuthScreen onAuthenticated={handleAuthenticated} />;
  }

  if (loading && !portal) {
    return (
      <div className="min-h-screen flex flex-col items-center justify-center bg-[#18050A] text-[#E6C49F] gap-3">
        <Coffee className="w-10 h-10 animate-bounce" />
        <p className="text-sm font-extrabold">جاري تحميل بطاقة ROMA Club...</p>
      </div>
    );
  }

  return (
    <div className="min-h-screen bg-[#18050A] text-[#FAF5EE] pb-24">
      {/* Top Bar */}
      <header className="sticky top-0 z-30 bg-[#18050A]/95 backdrop-blur-md border-b border-[#E6C49F]/15 px-4 py-3">
        <div className="max-w-lg mx-auto flex items-center justify-between">
          <div className="flex items-center gap-2">
            <img src="/icon.png" alt="ROMA" className="w-8 h-8 rounded-xl border border-[#E6C49F]/30" />
            <div>
              <h1 className="text-sm font-black text-white leading-none">ROMA Club</h1>
              <p className="text-[10px] text-[#E6C49F]/80 font-bold mt-0.5">مقهى روما</p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => loadPortal(token, true)}
              className="p-2 rounded-xl bg-[#270811] border border-[#E6C49F]/20 text-[#E6C49F] hover:bg-[#350B17]"
              title="تحديث الرصيد"
            >
              <RefreshCw className={`w-4 h-4 ${refreshing ? 'animate-spin' : ''}`} />
            </button>
            <button
              type="button"
              onClick={handleLogout}
              className="flex items-center gap-1 px-3 py-2 rounded-xl bg-red-950/50 border border-red-800/40 text-red-200 text-xs font-bold"
            >
              <LogOut className="w-3.5 h-3.5" />
              <span>خروج</span>
            </button>
          </div>
        </div>
      </header>

      {/* Main Content */}
      <main className="max-w-lg mx-auto px-4 pt-4 space-y-4">
        {activeTab === 'card' && (
          <>
            <BarcodeCard customer={portal?.customer} />

            {/* Live Progress Based on Admin Rules */}
            <section className="rounded-3xl bg-[#230710] border border-[#E6C49F]/20 p-4 space-y-3.5">
              <div className="flex items-center justify-between">
                <h3 className="text-sm font-black text-white flex items-center gap-1.5">
                  <Sparkles className="w-4 h-4 text-[#E6C49F]" />
                  <span>تقدمك نحو المكافأة القادمة</span>
                </h3>
                <span className="text-[11px] font-bold text-[#E6C49F]/80">
                  الزيارات: {portal?.customer?.total_visits || 0}
                </span>
              </div>

              {progress.showPoints && (
                <div className="space-y-1.5">
                  <div className="flex items-center justify-between text-xs font-extrabold">
                    <span className="text-[#E6C49F]">⭐ رصيد النقاط</span>
                    <span className="text-white">
                      {progress.points} / {progress.pointsTarget} نقطة
                    </span>
                  </div>
                  <div className="w-full h-3 rounded-full bg-[#140307] overflow-hidden border border-[#E6C49F]/15">
                    <div
                      className="h-full rounded-full bg-gradient-to-l from-[#E6C49F] to-[#C8844E] transition-all duration-500"
                      style={{ width: `${progress.pointsPercent}%` }}
                    />
                  </div>
                  <p className="text-[11px] text-[#E6C49F]/75 font-semibold">
                    {progress.pointsRemaining > 0
                      ? `متبقي ${progress.pointsRemaining} نقطة للحصول على: ${portal?.settings?.auto_reward_title || 'مكافأة روما'}`
                      : 'مبروك! أكملت هدف النقاط 🎉'}
                  </p>
                </div>
              )}

              {progress.showStamps && (
                <div className="space-y-2">
                  <div className="flex items-center justify-between text-xs font-extrabold">
                    <span className="text-emerald-300">☕ أختام الزيارات</span>
                    <span className="text-white">
                      {progress.stamps} / {progress.stampsTarget} أختام
                    </span>
                  </div>
                  <div className="grid grid-cols-7 gap-1.5">
                    {Array.from({ length: Math.min(14, progress.stampsTarget) }).map((_, idx) => {
                      const filled = idx < progress.stamps;
                      return (
                        <div
                          key={idx}
                          className={`h-9 rounded-xl flex items-center justify-center border transition-all ${
                            filled
                              ? 'bg-emerald-500/20 border-emerald-400 text-emerald-300'
                              : 'bg-[#140307] border-[#E6C49F]/15 text-[#E6C49F]/25'
                          }`}
                        >
                          <Coffee className="w-4 h-4" />
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}
            </section>

            {/* Quick Available Rewards Preview */}
            {availableRewards.length > 0 && (
              <section
                onClick={() => setActiveTab('rewards')}
                className="rounded-3xl bg-gradient-to-l from-emerald-950/70 to-[#230710] border border-emerald-400/40 p-4 cursor-pointer active:scale-[0.99] transition-transform"
              >
                <div className="flex items-center justify-between">
                  <div className="flex items-center gap-2.5">
                    <div className="w-10 h-10 rounded-2xl bg-emerald-500/20 border border-emerald-400/40 flex items-center justify-center">
                      <Gift className="w-5 h-5 text-emerald-300" />
                    </div>
                    <div>
                      <p className="text-sm font-black text-emerald-200">
                        لديك {availableRewards.length} هدية جاهزة للاستخدام الآن! 🎉
                      </p>
                      <p className="text-[11px] text-emerald-100/80 font-semibold mt-0.5">
                        {availableRewards[0].title} — أبرز الكرت للكاشير لاستبدالها
                      </p>
                    </div>
                  </div>
                </div>
              </section>
            )}

            <PushBanner
              token={token}
              vapidPublicKey={portal?.settings?.vapid_public_key}
              initialSubscribed={portal?.has_push_subscription}
            />
          </>
        )}

        {activeTab === 'rewards' && (
          <section className="space-y-3">
            <h2 className="text-base font-black text-white flex items-center gap-2">
              <Gift className="w-5 h-5 text-[#E6C49F]" />
              <span>هداياي وكوبوناتي ({availableRewards.length} متاحة)</span>
            </h2>

            {(portal?.rewards || []).length === 0 ? (
              <div className="rounded-3xl bg-[#230710] border border-[#E6C49F]/15 p-8 text-center">
                <Gift className="w-10 h-10 text-[#E6C49F]/40 mx-auto mb-2" />
                <p className="text-sm font-bold text-[#E6C49F]">لا توجد هدايا مضافة حالياً</p>
                <p className="text-xs text-[#E6C49F]/65 mt-1">
                  امسح كرتك في كل زيارة لتجمع النقاط وتفتح هداياك تلقائياً!
                </p>
              </div>
            ) : (
              (portal?.rewards || []).map((reward) => {
                const isAvail = reward.status === 'Available';
                return (
                  <div
                    key={reward.id}
                    className={`rounded-2xl p-4 border ${
                      isAvail
                        ? 'bg-[#260912] border-emerald-400/45 shadow-md'
                        : 'bg-[#1D060D] border-[#E6C49F]/10 opacity-65'
                    }`}
                  >
                    <div className="flex items-start justify-between gap-2">
                      <div>
                        <p className="text-sm font-black text-white">{reward.title}</p>
                        <p className="text-xs font-bold text-[#E6C49F] mt-1">
                          {formatRewardBadge(reward)}
                        </p>
                      </div>
                      <span
                        className={`px-2.5 py-1 rounded-full text-[10px] font-extrabold ${
                          isAvail
                            ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-400/40'
                            : 'bg-neutral-800 text-neutral-300'
                        }`}
                      >
                        {isAvail ? 'متاحة الآن' : reward.status === 'Redeemed' ? 'تم الاستخدام' : 'منتهية'}
                      </span>
                    </div>
                    {isAvail && (
                      <p className="text-[11px] text-emerald-200/85 font-semibold mt-2 flex items-center gap-1">
                        <CheckCircle2 className="w-3.5 h-3.5" />
                        أبرز الباركود للكاشير لتطبيق هذه الهدية فوراً على فاتورتك
                      </p>
                    )}
                  </div>
                );
              })
            )}
          </section>
        )}

        {activeTab === 'notifs' && (
          <section className="space-y-3">
            <h2 className="text-base font-black text-white flex items-center gap-2">
              <Bell className="w-5 h-5 text-[#E6C49F]" />
              <span>العروض والإشعارات</span>
            </h2>

            {(portal?.notifications || []).length === 0 ? (
              <div className="rounded-3xl bg-[#230710] border border-[#E6C49F]/15 p-8 text-center">
                <Bell className="w-10 h-10 text-[#E6C49F]/40 mx-auto mb-2" />
                <p className="text-sm font-bold text-[#E6C49F]">لا توجد إشعارات بعد</p>
              </div>
            ) : (
              (portal?.notifications || []).map((n) => (
                <div key={n.id} className="rounded-2xl bg-[#240710] border border-[#E6C49F]/20 p-4">
                  <div className="flex items-start justify-between gap-2">
                    <p className="text-sm font-black text-white">{n.title}</p>
                    <span className="text-[10px] text-[#E6C49F]/65 font-semibold shrink-0 flex items-center gap-1">
                      <Clock className="w-3 h-3" />
                      {new Date(n.created_at).toLocaleDateString('ar-EG')}
                    </span>
                  </div>
                  <p className="text-xs text-[#FAF5EE]/85 font-semibold mt-1.5 leading-relaxed">{n.body}</p>
                </div>
              ))
            )}
          </section>
        )}

        {activeTab === 'history' && (
          <section className="space-y-3">
            <h2 className="text-base font-black text-white flex items-center gap-2">
              <History className="w-5 h-5 text-[#E6C49F]" />
              <span>سجل زياراتي ونقاطي</span>
            </h2>

            {(portal?.transactions || []).length === 0 ? (
              <div className="rounded-3xl bg-[#230710] border border-[#E6C49F]/15 p-8 text-center">
                <History className="w-10 h-10 text-[#E6C49F]/40 mx-auto mb-2" />
                <p className="text-sm font-bold text-[#E6C49F]">لم تُسجل زيارات بعد</p>
              </div>
            ) : (
              (portal?.transactions || []).map((tx) => (
                <div key={tx.id} className="rounded-2xl bg-[#240710] border border-[#E6C49F]/15 p-3.5 flex items-center justify-between gap-2">
                  <div>
                    <p className="text-xs font-extrabold text-white">{tx.notes || tx.tx_type}</p>
                    <p className="text-[10px] text-[#E6C49F]/65 font-semibold mt-0.5">
                      {new Date(tx.created_at).toLocaleString('ar-EG')}
                    </p>
                  </div>
                  <div className="text-left shrink-0">
                    {tx.points_delta !== 0 && (
                      <p className={`text-xs font-black ${tx.points_delta > 0 ? 'text-emerald-300' : 'text-amber-300'}`}>
                        {tx.points_delta > 0 ? `+${tx.points_delta}` : tx.points_delta} نقطة
                      </p>
                    )}
                    {tx.stamps_delta !== 0 && (
                      <p className={`text-xs font-black ${tx.stamps_delta > 0 ? 'text-emerald-300' : 'text-amber-300'}`}>
                        {tx.stamps_delta > 0 ? `+${tx.stamps_delta}` : tx.stamps_delta} ختم
                      </p>
                    )}
                  </div>
                </div>
              ))
            )}
          </section>
        )}
      </main>

      {/* Bottom Navigation Bar */}
      <nav className="fixed bottom-0 inset-x-0 z-30 bg-[#1B050B]/95 backdrop-blur-md border-t border-[#E6C49F]/20 px-2 pb-[max(8px,env(safe-area-inset-bottom))] pt-2">
        <div className="max-w-lg mx-auto grid grid-cols-4 gap-1">
          <button
            type="button"
            onClick={() => setActiveTab('card')}
            className={`py-2 rounded-2xl flex flex-col items-center gap-1 text-[11px] font-extrabold transition-all ${
              activeTab === 'card' ? 'bg-[#E6C49F]/15 text-[#E6C49F]' : 'text-[#FAF5EE]/60'
            }`}
          >
            <CreditCard className="w-5 h-5" />
            <span>كرتي</span>
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('rewards')}
            className={`py-2 rounded-2xl flex flex-col items-center gap-1 text-[11px] font-extrabold relative transition-all ${
              activeTab === 'rewards' ? 'bg-[#E6C49F]/15 text-[#E6C49F]' : 'text-[#FAF5EE]/60'
            }`}
          >
            <Gift className="w-5 h-5" />
            <span>الهدايا</span>
            {availableRewards.length > 0 && (
              <span className="absolute top-1 left-4 min-w-[18px] h-[18px] px-1 rounded-full bg-emerald-500 text-[#120408] text-[10px] font-black flex items-center justify-center">
                {availableRewards.length}
              </span>
            )}
          </button>

          <button
            type="button"
            onClick={openNotificationsTab}
            className={`py-2 rounded-2xl flex flex-col items-center gap-1 text-[11px] font-extrabold relative transition-all ${
              activeTab === 'notifs' ? 'bg-[#E6C49F]/15 text-[#E6C49F]' : 'text-[#FAF5EE]/60'
            }`}
          >
            <Bell className="w-5 h-5" />
            <span>العروض</span>
            {unreadCount > 0 && (
              <span className="absolute top-1 left-4 min-w-[18px] h-[18px] px-1 rounded-full bg-red-500 text-white text-[10px] font-black flex items-center justify-center">
                {unreadCount}
              </span>
            )}
          </button>

          <button
            type="button"
            onClick={() => setActiveTab('history')}
            className={`py-2 rounded-2xl flex flex-col items-center gap-1 text-[11px] font-extrabold transition-all ${
              activeTab === 'history' ? 'bg-[#E6C49F]/15 text-[#E6C49F]' : 'text-[#FAF5EE]/60'
            }`}
          >
            <History className="w-5 h-5" />
            <span>السجل</span>
          </button>
        </div>
      </nav>
    </div>
  );
}
