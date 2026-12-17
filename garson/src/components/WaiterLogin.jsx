import React, { useState, useEffect, useCallback } from 'react';
import { Coffee, Lock, Delete, CheckCircle2, AlertCircle, X } from 'lucide-react';
import { sounds } from '../lib/audio';
import { getSupabase } from '../lib/supabase';
import { matchWaiterLocally, normalizeDigits } from '../lib/orderHelpers';

export default function WaiterLogin({ onSelectWaiter, waiters = [] }) {
  const [pin, setPin] = useState('');
  const [errorMsg, setErrorMsg] = useState('');
  const [matchedWaiter, setMatchedWaiter] = useState(null);
  const [isShaking, setIsShaking] = useState(false);
  const [isVerifying, setIsVerifying] = useState(false);

  const effectiveWaiters = Array.isArray(waiters) ? waiters : [];

  const triggerReject = useCallback((msg = 'رمز PIN غير صحيح، حاول مجدداً') => {
    sounds.playDelete();
    setErrorMsg(msg);
    setIsShaking(true);
    if (navigator.vibrate) navigator.vibrate([100, 50, 100]);
    setTimeout(() => {
      setIsShaking(false);
      setPin('');
    }, 700);
  }, []);

  const acceptWaiter = useCallback((found) => {
    sounds.playSuccess();
    setMatchedWaiter(found);
    setErrorMsg('');
    setTimeout(() => {
      onSelectWaiter(found);
    }, 420);
  }, [onSelectWaiter]);

  const verifyPin = useCallback(async (enteredPin) => {
    if (isVerifying || matchedWaiter) return;
    const normPin = normalizeDigits(String(enteredPin || '').trim());
    if (normPin.length < 4) return;

    // 1. Instant local verification against hashed (or legacy) waiter roster
    const localFound = matchWaiterLocally(effectiveWaiters, normPin);
    if (localFound) {
      acceptWaiter(localFound);
      return;
    }

    // 2. Fallback to hardened server-side verify_waiter_pin RPC if deployed in Supabase
    const supabase = getSupabase();
    if (supabase) {
      setIsVerifying(true);
      try {
        const { data, error } = await supabase.rpc('verify_waiter_pin', {
          p_pin: normPin,
          p_client_key: 'garson_pwa'
        });
        if (!error && data) {
          if (data.ok && data.waiter) {
            acceptWaiter(data.waiter);
            return;
          }
          if (data.error === 'LOCKED') {
            triggerReject(`تم قفل المحاولات مؤقتاً لمدة ${data.retry_after || 60} ثانية`);
            return;
          }
        }
      } catch {
        // RPC may not be deployed yet on older schema; fall through to standard rejection
      } finally {
        setIsVerifying(false);
      }
    }

    triggerReject('رمز PIN غير صحيح، حاول مجدداً');
  }, [effectiveWaiters, isVerifying, matchedWaiter, acceptWaiter, triggerReject]);

  const handleDigit = useCallback((digit) => {
    if (matchedWaiter || isVerifying || pin.length >= 8) return;
    sounds.playTap();
    setErrorMsg('');
    const newPin = pin + digit;
    setPin(newPin);

    const localFound = matchWaiterLocally(effectiveWaiters, newPin);
    if (localFound) {
      acceptWaiter(localFound);
      return;
    }

    const maxExpectedLen = Math.max(
      4,
      ...effectiveWaiters.map((w) => w.pinLength || (w.pin ? String(w.pin).length : 4))
    );
    const hasLongerPrefix = effectiveWaiters.some(
      (w) => w.pin && String(w.pin).startsWith(newPin) && String(w.pin).length > newPin.length
    );

    if (newPin.length >= maxExpectedLen && !hasLongerPrefix) {
      verifyPin(newPin);
    }
  }, [pin, matchedWaiter, isVerifying, effectiveWaiters, acceptWaiter, verifyPin]);

  const handleBackspace = useCallback(() => {
    if (matchedWaiter || isVerifying || pin.length === 0) return;
    sounds.playDelete();
    setErrorMsg('');
    setPin((prev) => prev.slice(0, -1));
  }, [matchedWaiter, isVerifying, pin.length]);

  const handleClear = useCallback(() => {
    if (matchedWaiter || isVerifying) return;
    sounds.playDelete();
    setErrorMsg('');
    setPin('');
  }, [matchedWaiter, isVerifying]);

  useEffect(() => {
    const handleKeyDown = (e) => {
      if (e.key >= '0' && e.key <= '9') {
        handleDigit(e.key);
      } else if (e.key === 'Backspace') {
        handleBackspace();
      } else if (e.key === 'Escape' || e.key === 'Delete') {
        handleClear();
      } else if (e.key === 'Enter' && pin.length >= 4) {
        verifyPin(pin);
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [pin, handleDigit, handleBackspace, handleClear, verifyPin]);

  const keypadSubLabels = {
    '1': '•', '2': 'ABC', '3': 'DEF',
    '4': 'GHI', '5': 'JKL', '6': 'MNO',
    '7': 'PQRS', '8': 'TUV', '9': 'WXYZ',
    '0': 'ROMA'
  };

  return (
    <div
      className="min-h-screen flex flex-col items-center justify-center p-4 bg-[#0A0502] relative overflow-hidden select-none"
      style={{
        paddingTop: 'max(20px, env(safe-area-inset-top, 20px))',
        paddingBottom: 'max(20px, env(safe-area-inset-bottom, 20px))'
      }}
    >
      <div className="absolute top-0 left-1/2 -translate-x-1/2 w-[550px] h-[350px] bg-gradient-to-b from-[#8C5A2B]/20 via-[#3D1E0B]/10 to-transparent rounded-full blur-[100px] pointer-events-none" />
      <div className="absolute -bottom-24 right-0 w-[300px] h-[300px] bg-[#D4A373]/10 rounded-full blur-[90px] pointer-events-none" />

      <div className="w-full max-w-[370px] bg-gradient-to-b from-[#180D05]/95 via-[#140A04]/95 to-[#0E0702]/98 border border-[#3E210D]/80 rounded-[32px] p-6 sm:p-7 shadow-[0_20px_50px_rgba(0,0,0,0.85)] text-center relative backdrop-blur-xl">
        <div className="absolute top-0 left-12 right-12 h-[1.5px] bg-gradient-to-r from-transparent via-[#D4A373]/70 to-transparent" />

        <div className="relative inline-block mb-3.5">
          <div className="w-16 h-16 rounded-[22px] bg-gradient-to-br from-[#E2B788] via-[#C68B59] to-[#80481F] p-[2px] shadow-[0_8px_25px_rgba(212,163,115,0.25)] mx-auto flex items-center justify-center">
            <div className="w-full h-full bg-[#1A0E05] rounded-[20px] flex items-center justify-center text-[#D4A373]">
              <Coffee className="w-8 h-8 drop-shadow-[0_2px_8px_rgba(212,163,115,0.4)]" />
            </div>
          </div>
          <span className="absolute -bottom-1 -right-1 px-2 py-0.5 rounded-full bg-[#D4A373] text-[#120A04] text-[9px] font-black shadow-md uppercase tracking-wider">
            v3.2
          </span>
        </div>

        <h1 className="text-2xl font-black text-[#FDF8F2] tracking-wider mb-1 flex items-center justify-center gap-1.5 font-sans">
          <span>ROMA CAFE</span>
          <span className="text-[#D4A373] text-sm">☕</span>
        </h1>
        <p className="text-[11.5px] text-[#DDB892]/80 font-bold mb-5 flex items-center justify-center gap-1.5">
          <Lock className="w-3 h-3 text-[#D4A373]" />
          <span>تطبيق الجارسون الذكي • تسجيل الدخول</span>
        </p>

        {/* Dynamic PIN Indicator Dots */}
        <div className={`flex items-center justify-center gap-3.5 mb-5 h-8 ${isShaking ? 'animate-bounce' : ''}`}>
          {Array.from({ length: Math.max(4, Math.min(8, pin.length + (pin.length >= 4 && pin.length < 8 ? 1 : 0))) }).map((_, idx) => {
            const isFilled = pin.length > idx;
            return (
              <div
                key={idx}
                className={`transition-all duration-300 rounded-full flex items-center justify-center ${
                  errorMsg
                    ? 'w-4 h-4 bg-red-500 shadow-[0_0_15px_#EF4444] scale-110'
                    : isFilled
                    ? 'w-4 h-4 bg-gradient-to-br from-[#F5D0A9] to-[#C48C56] shadow-[0_0_14px_rgba(212,163,115,0.9)] scale-125'
                    : 'w-3.5 h-3.5 bg-[#251408] border border-[#4E2A12]/80'
                }`}
              >
                {isFilled && !errorMsg && (
                  <div className="w-1.5 h-1.5 bg-[#120A04] rounded-full" />
                )}
              </div>
            );
          })}
        </div>

        {/* Status / Greeting Message */}
        <div className="min-h-[30px] mb-4 flex items-center justify-center">
          {matchedWaiter ? (
            <div className="flex items-center gap-2 px-3 py-1 rounded-full bg-emerald-950/70 border border-emerald-500/40 text-emerald-300 text-xs font-black shadow-lg animate-fade-in">
              <CheckCircle2 className="w-4 h-4 text-emerald-400" />
              <span>مرحباً، {matchedWaiter.name} 👋 جاري الدخول...</span>
            </div>
          ) : errorMsg ? (
            <div className="flex items-center gap-1.5 px-3 py-1 rounded-full bg-red-950/70 border border-red-500/40 text-red-300 text-xs font-bold animate-fade-in">
              <AlertCircle className="w-3.5 h-3.5 text-red-400" />
              <span>{errorMsg}</span>
            </div>
          ) : isVerifying ? (
            <span className="text-[11px] text-[#D4A373] font-bold">جاري التحقق من الرمز...</span>
          ) : effectiveWaiters.length === 0 ? (
            <span className="text-[11px] text-amber-300/80 font-bold">
              🔄 جاري تحميل حسابات الموظفين من الكاشير...
            </span>
          ) : (
            <span className="text-[11px] text-[#CBB198]/75 font-semibold tracking-wide">
              أدخل رمز PIN الخاص بك
            </span>
          )}
        </div>

        {/* Luxury Tactile Keypad Grid (3x4) */}
        <div className="grid grid-cols-3 gap-2.5 sm:gap-3 mb-4">
          {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((num) => (
            <button
              key={num}
              type="button"
              onClick={() => handleDigit(String(num))}
              className="h-16 rounded-[20px] bg-gradient-to-b from-[#261509] to-[#1C0F06] border border-[#4A260E]/90 text-[#FDF8F2] flex flex-col items-center justify-center touch-active transition-all duration-150 hover:border-[#D4A373]/60 hover:from-[#331C0C] active:scale-95 active:shadow-inner shadow-[0_5px_15px_rgba(0,0,0,0.5)] group"
            >
              <span className="text-2xl font-black tracking-tight leading-none group-hover:scale-105 transition-transform">
                {num}
              </span>
              <span className="text-[9px] font-bold text-[#8C5D35] tracking-widest uppercase mt-0.5 group-hover:text-[#D4A373] transition-colors">
                {keypadSubLabels[String(num)]}
              </span>
            </button>
          ))}

          <button
            type="button"
            onClick={handleClear}
            className="h-16 rounded-[20px] bg-gradient-to-b from-[#1E1007] to-[#140A04] border border-[#3E1F0B]/80 text-[#DDB892] text-xs font-bold flex flex-col items-center justify-center touch-active transition-all active:scale-95 hover:bg-[#2A160A] shadow-sm"
            title="مسح الكل"
          >
            <X className="w-4 h-4 mb-0.5 text-[#D4A373]" />
            <span className="text-[11px] font-black">مسح</span>
          </button>

          <button
            type="button"
            onClick={() => handleDigit('0')}
            className="h-16 rounded-[20px] bg-gradient-to-b from-[#261509] to-[#1C0F06] border border-[#4A260E]/90 text-[#FDF8F2] flex flex-col items-center justify-center touch-active transition-all duration-150 hover:border-[#D4A373]/60 hover:from-[#331C0C] active:scale-95 active:shadow-inner shadow-[0_5px_15px_rgba(0,0,0,0.5)] group"
          >
            <span className="text-2xl font-black tracking-tight leading-none group-hover:scale-105 transition-transform">
              0
            </span>
            <span className="text-[9px] font-bold text-[#8C5D35] tracking-widest mt-0.5 group-hover:text-[#D4A373] transition-colors">
              ROMA
            </span>
          </button>

          <button
            type="button"
            onClick={handleBackspace}
            className="h-16 rounded-[20px] bg-gradient-to-b from-[#221008] to-[#180A04] border border-[#4A220E]/80 text-[#E07A5F] flex flex-col items-center justify-center touch-active transition-all active:scale-95 hover:border-red-800/60 hover:bg-red-950/20 shadow-sm"
            title="تراجع"
          >
            <Delete className="w-5 h-5 text-[#E07A5F]" />
            <span className="text-[10px] font-bold mt-0.5">تراجع</span>
          </button>
        </div>

        {/* Manual submit button for 5-8 digit PINs */}
        {pin.length >= 4 && !matchedWaiter && (
          <button
            type="button"
            disabled={isVerifying}
            onClick={() => verifyPin(pin)}
            className="w-full mb-3 py-2.5 rounded-2xl bg-[#D4A373] text-[#120A04] font-black text-sm shadow-md active:scale-95 transition-all"
          >
            {isVerifying ? 'جاري التحقق...' : 'دخول'}
          </button>
        )}

        <div className="pt-3 border-t border-[#361E0D]/60 text-[11px] text-[#A67C52] flex items-center justify-center gap-1.5">
          <Lock className="w-3 h-3 text-[#D4A373]/70" />
          <span className="text-[#A67C52] font-semibold text-[10.5px]">نظام محمي ومشفر • روما كافيه POS</span>
        </div>
      </div>
    </div>
  );
}
