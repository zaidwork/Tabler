import React, { useState, useEffect } from 'react';
import { Coffee, Lock, Delete, Shield, CheckCircle2, AlertCircle } from 'lucide-react';
import { sounds } from '../lib/audio';

export default function WaiterLogin({ onSelectWaiter, waiters = [] }) {
  const [pin, setPin] = useState('');
  const [error, setError] = useState(false);
  const [matchedWaiter, setMatchedWaiter] = useState(null);
  const [isShaking, setIsShaking] = useState(false);

  // Only use authentic waiters synced from Cashier Admin
  const effectiveWaiters = Array.isArray(waiters) ? waiters : [];

  // Handle number click
  const handleDigit = (digit) => {
    if (matchedWaiter || pin.length >= 8) return;
    sounds.playTap();
    setError(false);
    const newPin = pin + digit;
    setPin(newPin);

    const found = effectiveWaiters.find(w => w.pin === newPin || w.pin === String(newPin));
    if (found) {
      verifyPin(newPin);
    } else if (newPin.length >= 4 && !effectiveWaiters.some(w => String(w.pin).startsWith(newPin))) {
      verifyPin(newPin);
    }
  };

  // Handle backspace
  const handleBackspace = () => {
    if (matchedWaiter || pin.length === 0) return;
    sounds.playDelete();
    setError(false);
    setPin(prev => prev.slice(0, -1));
  };

  // Handle clear
  const handleClear = () => {
    if (matchedWaiter) return;
    sounds.playDelete();
    setError(false);
    setPin('');
  };

  // Verify PIN against waiters
  const verifyPin = (enteredPin) => {
    const found = effectiveWaiters.find(w => w.pin === enteredPin || w.pin === String(enteredPin));
    if (found) {
      sounds.playSuccess();
      setMatchedWaiter(found);
      setError(false);
      setTimeout(() => {
        onSelectWaiter(found);
      }, 500);
    } else {
      sounds.playDelete();
      setError(true);
      setIsShaking(true);
      if (navigator.vibrate) navigator.vibrate([100, 50, 100]);
      setTimeout(() => {
        setIsShaking(false);
        setPin('');
      }, 700);
    }
  };

  // Physical keyboard listener
  useEffect(() => {
    const handleKeyDown = (e) => {
      if (e.key >= '0' && e.key <= '9') {
        handleDigit(e.key);
      } else if (e.key === 'Backspace') {
        handleBackspace();
      } else if (e.key === 'Escape' || e.key === 'Delete') {
        handleClear();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [pin, matchedWaiter]);

  return (
    <div 
      className="min-h-screen flex flex-col items-center justify-center p-4 bg-gradient-to-b from-[#120A04] via-[#160D06] to-[#0D0703]"
      style={{
        paddingTop: 'max(16px, env(safe-area-inset-top, 16px))',
        paddingBottom: 'max(16px, env(safe-area-inset-bottom, 16px))',
      }}
    >
      <div className="w-full max-w-sm bg-[#1B0F06] border border-[#361E0D] rounded-3xl p-6 sm:p-7 shadow-2xl text-center relative overflow-hidden">
        
        {/* Ambient Top Glow */}
        <div className="absolute -top-20 left-1/2 -translate-x-1/2 w-48 h-48 bg-[#D4A373]/10 rounded-full blur-3xl pointer-events-none" />

        {/* Logo & Header */}
        <div className="w-16 h-16 rounded-2xl bg-gradient-to-br from-[#D4A373] to-[#8C6239] flex items-center justify-center text-[#120A04] mx-auto mb-3 shadow-lg shadow-[#D4A373]/20">
          <Coffee className="w-8 h-8" />
        </div>
        <h1 className="text-2xl font-black text-[#F5EBE0] tracking-wide mb-0.5">OMERTA CAFE</h1>
        <p className="text-xs text-[#DDB892] font-semibold mb-6 flex items-center justify-center gap-1.5">
          <Lock className="w-3.5 h-3.5 text-[#D4A373]" />
          <span>تسجيل دخول الجارسون بواسطة رمز PIN</span>
        </p>

        {/* PIN Indicators */}
        <div className={`flex items-center justify-center gap-3 mb-6 ${isShaking ? 'animate-bounce' : ''}`}>
          {Array.from({ length: Math.max(4, Math.min(8, pin.length + 1)) }).map((_, idx) => {
            const isFilled = pin.length > idx;
            return (
              <div
                key={idx}
                className={`w-3.5 h-3.5 rounded-full transition-all duration-200 ${
                  error
                    ? 'bg-red-500 shadow-[0_0_10px_#EF4444]'
                    : isFilled
                    ? 'bg-[#D4A373] shadow-[0_0_10px_#D4A373] scale-125'
                    : 'bg-[#251408] border-2 border-[#42250F]'
                }`}
              />
            );
          })}
        </div>

        {/* Status / Feedback Message */}
        <div className="min-h-[28px] mb-4 flex items-center justify-center">
          {matchedWaiter ? (
            <div className="flex items-center gap-1.5 text-emerald-400 text-sm font-bold animate-fade-in">
              <CheckCircle2 className="w-4 h-4" />
              <span>مرحباً بك، {matchedWaiter.name} 👋</span>
            </div>
          ) : error ? (
            <div className="flex items-center gap-1.5 text-red-400 text-xs font-bold animate-fade-in">
              <AlertCircle className="w-4 h-4" />
              <span>رمز PIN غير صحيح، يرجى المحاولة ثانية</span>
            </div>
          ) : effectiveWaiters.length === 0 ? (
            <span className="text-[11px] text-[#DDB892]/80 font-semibold">
              🔒 يرجى إضافة حساب جارسون من شاشة إدارة الكاشير أولاً
            </span>
          ) : (
            <span className="text-[11px] text-[#DDB892]/70 font-medium">
              أدخل رمز المرور الخاص بك
            </span>
          )}
        </div>

        {/* Touch Keypad Grid (3 columns) */}
        <div className="grid grid-cols-3 gap-2.5 mb-3">
          {[1, 2, 3, 4, 5, 6, 7, 8, 9].map((num) => (
            <button
              key={num}
              type="button"
              onClick={() => handleDigit(String(num))}
              className="h-14 rounded-2xl bg-[#251408] border border-[#42250F] text-[#F5EBE0] text-xl font-black flex items-center justify-center touch-active hover:bg-[#361E0D] hover:border-[#D4A373]/50 transition-all active:scale-95 shadow-md"
            >
              {num}
            </button>
          ))}

          {/* Row 4: Clear, 0, Backspace */}
          <button
            type="button"
            onClick={handleClear}
            className="h-14 rounded-2xl bg-[#1B0F06] border border-[#361E0D] text-[#DDB892] text-xs font-bold flex items-center justify-center touch-active hover:bg-[#251408] transition-all active:scale-95"
            title="مسح الكل"
          >
            مسح
          </button>

          <button
            type="button"
            onClick={() => handleDigit('0')}
            className="h-14 rounded-2xl bg-[#251408] border border-[#42250F] text-[#F5EBE0] text-xl font-black flex items-center justify-center touch-active hover:bg-[#361E0D] hover:border-[#D4A373]/50 transition-all active:scale-95 shadow-md"
          >
            0
          </button>

          <button
            type="button"
            onClick={handleBackspace}
            className="h-14 rounded-2xl bg-[#1B0F06] border border-[#361E0D] text-[#E07A5F] flex items-center justify-center touch-active hover:bg-red-950/40 hover:border-red-900/50 transition-all active:scale-95"
            title="حذف رقم"
          >
            <Delete className="w-5 h-5" />
          </button>
        </div>

        {/* Safe Badge Footer */}
        <div className="pt-3 border-t border-[#361E0D]/60 flex items-center justify-center gap-1.5 text-[11px] text-[#8C6239]">
          <Shield className="w-3.5 h-3.5 text-[#D4A373]" />
          <span>يتم تحديد أسماء ورموز الجارسونات من شاشة إدارة الكاشير</span>
        </div>

      </div>
    </div>
  );
}
