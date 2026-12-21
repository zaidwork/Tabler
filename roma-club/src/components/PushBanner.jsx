import React, { useEffect, useState } from 'react';
import { BellRing, CheckCircle2, Download, ShieldCheck, Smartphone } from 'lucide-react';
import { savePushSubscription } from '../lib/supabase';
import { urlBase64ToUint8Array } from '../lib/loyaltyHelpers';

export default function PushBanner({ token, vapidPublicKey, initialSubscribed }) {
  const [subscribed, setSubscribed] = useState(Boolean(initialSubscribed));
  const [busy, setBusy] = useState(false);
  const [feedback, setFeedback] = useState('');
  const [installPrompt, setInstallPrompt] = useState(null);
  const [installedNow, setInstalledNow] = useState(false);

  const isIos = /iPad|iPhone|iPod/.test(navigator.userAgent);
  const isStandalone =
    window.matchMedia?.('(display-mode: standalone)').matches || window.navigator.standalone === true;
  const isSecure = Boolean(window.isSecureContext);
  const pushSupported =
    isSecure && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;

  // Capture Android/Desktop native PWA install prompt
  useEffect(() => {
    const onBeforeInstall = (e) => {
      e.preventDefault();
      setInstallPrompt(e);
    };
    const onAppInstalled = () => {
      setInstallPrompt(null);
      setInstalledNow(true);
    };
    window.addEventListener('beforeinstallprompt', onBeforeInstall);
    window.addEventListener('appinstalled', onAppInstalled);
    return () => {
      window.removeEventListener('beforeinstallprompt', onBeforeInstall);
      window.removeEventListener('appinstalled', onAppInstalled);
    };
  }, []);

  // Auto-sync an already-granted browser push subscription silently on mount
  useEffect(() => {
    if (!pushSupported || !token || !vapidPublicKey) return;
    if (Notification.permission !== 'granted') return;

    let cancelled = false;
    (async () => {
      try {
        const reg = await navigator.serviceWorker.ready;
        const existing = await reg.pushManager.getSubscription();
        if (existing && !cancelled) {
          const res = await savePushSubscription(token, existing);
          if (res?.ok && !cancelled) setSubscribed(true);
        }
      } catch {
        // ignore silent sync failures
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [pushSupported, token, vapidPublicKey]);

  const handleInstallPwa = async () => {
    if (!installPrompt) return;
    try {
      installPrompt.prompt();
      const choice = await installPrompt.userChoice;
      if (choice?.outcome === 'accepted') {
        setInstalledNow(true);
      }
      setInstallPrompt(null);
    } catch {
      // ignore
    }
  };

  const handleEnablePush = async () => {
    setFeedback('');
    if (!vapidPublicKey) {
      setFeedback('خدمة الإشعارات قيد التفعيل من الإدارة.');
      return;
    }

    setBusy(true);
    try {
      const perm = await Notification.requestPermission();
      if (perm !== 'granted') {
        setFeedback('تم رفض إذن الإشعارات — يمكنك تفعيله لاحقاً من إعدادات المتصفح.');
        return;
      }

      const reg = await navigator.serviceWorker.ready;
      let sub = await reg.pushManager.getSubscription();
      if (!sub) {
        sub = await reg.pushManager.subscribe({
          userVisibleOnly: true,
          applicationServerKey: urlBase64ToUint8Array(vapidPublicKey),
        });
      }

      const res = await savePushSubscription(token, sub);
      if (res?.ok) {
        setSubscribed(true);
      } else {
        setFeedback('تعذر حفظ اشتراك الإشعارات. حاول مجدداً.');
      }
    } catch (err) {
      setFeedback(err.message || 'تعذر تفعيل الإشعارات على هذا الجهاز.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-2.5">
      {/* Native 1-Click PWA Install Card (Android / Chrome / Edge) */}
      {!isStandalone && !installedNow && installPrompt && (
        <div className="rounded-2xl bg-[#2E0B15] border border-[#E6C49F]/35 p-3.5 flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-[#E6C49F]/15 border border-[#E6C49F]/30 flex items-center justify-center shrink-0">
              <Download className="w-4 h-4 text-[#E6C49F]" />
            </div>
            <div>
              <p className="text-xs font-extrabold text-white">ثبّت كرت ROMA Club كتطبيق</p>
              <p className="text-[11px] text-[#E6C49F]/75 font-semibold">يفتح الباركود فوراً حتى بدون إنترنت</p>
            </div>
          </div>
          <button
            type="button"
            onClick={handleInstallPwa}
            className="px-3.5 py-2 rounded-xl bg-[#E6C49F] text-[#22070E] font-black text-xs shrink-0 active:scale-95 transition-transform"
          >
            تثبيت الآن
          </button>
        </div>
      )}

      {/* Web Push Notifications Card */}
      {subscribed ? (
        <div className="rounded-2xl bg-emerald-950/40 border border-emerald-500/30 px-4 py-3 flex items-center gap-2.5 text-xs text-emerald-200 font-bold">
          <CheckCircle2 className="w-4 h-4 text-emerald-400 shrink-0" />
          <span>إشعارات الهدايا والعروض الفورية مفعّلة على هاتفك بنجاح!</span>
        </div>
      ) : (
        <div className="rounded-2xl bg-[#280912] border border-[#E6C49F]/25 p-4 space-y-2.5">
          <div className="flex items-start gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-[#E6C49F]/15 border border-[#E6C49F]/30 flex items-center justify-center shrink-0">
              <BellRing className="w-4 h-4 text-[#E6C49F]" />
            </div>
            <div>
              <p className="text-xs font-extrabold text-white">فعّل إشعارات الهدايا والعروض الفورية</p>
              <p className="text-[11px] text-[#E6C49F]/75 font-semibold mt-0.5">
                لتصلك نقاطك الجديدة وعروض مقهى روما وهدية عيد ميلادك فوراً على شاشة الهاتف.
              </p>
            </div>
          </div>

          {!isSecure ? (
            <div className="rounded-xl bg-[#18050A] border border-[#E6C49F]/20 p-3 text-[11px] text-[#E6C49F]/85 font-semibold flex items-start gap-2">
              <ShieldCheck className="w-4 h-4 text-[#E6C49F] shrink-0 mt-0.5" />
              <span>إشعارات الجوال وتثبيت التطبيق تتفعّل تلقائياً عبر رابط الموقع الآمن (HTTPS على Netlify).</span>
            </div>
          ) : isIos && !isStandalone ? (
            <div className="rounded-xl bg-[#18050A] border border-[#E6C49F]/20 p-3 text-[11px] text-[#FAF5EE]/90 font-semibold flex items-start gap-2">
              <Smartphone className="w-4 h-4 text-[#E6C49F] shrink-0 mt-0.5" />
              <span>
                لمستخدمي iPhone: اضغط زر <strong>المشاركة ⬆️</strong> في أسفل Safari ثم اختر{' '}
                <strong>«إضافة إلى الشاشة الرئيسية»</strong>، وبعدها افتح تطبيق ROMA Club من الشاشة الرئيسية لتفعيل الإشعارات.
              </span>
            </div>
          ) : pushSupported ? (
            <button
              type="button"
              disabled={busy}
              onClick={handleEnablePush}
              className="w-full py-2.5 rounded-xl bg-[#E6C49F] text-[#22070E] font-extrabold text-xs shadow hover:brightness-105 active:scale-[0.99] transition-all disabled:opacity-50"
            >
              {busy ? 'جاري التفعيل...' : '🔔 تفعيل إشعارات الجوال الآن'}
            </button>
          ) : (
            <p className="text-[11px] text-[#E6C49F]/70 font-semibold">
              ثبّت التطبيق على الشاشة الرئيسية لمتابعة كافة عروضك وهداياك بسهولة.
            </p>
          )}

          {feedback && <p className="text-[11px] text-amber-300 font-bold">{feedback}</p>}
        </div>
      )}
    </div>
  );
}
