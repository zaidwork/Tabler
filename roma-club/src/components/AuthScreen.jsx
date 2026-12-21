import React, { useState } from 'react';
import { Coffee, User, Phone, Lock, Calendar, Eye, EyeOff, Sparkles, CheckCircle2, AlertCircle } from 'lucide-react';
import { loginCustomer, registerCustomer } from '../lib/supabase';
import { normalizePhone, validateRegistrationForm } from '../lib/loyaltyHelpers';

export default function AuthScreen({ onAuthenticated }) {
  const [mode, setMode] = useState('register'); // 'register' | 'login'
  const [fullName, setFullName] = useState('');
  const [phone, setPhone] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [birthDate, setBirthDate] = useState('');
  const [showPwd, setShowPwd] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  const passwordsMatch = password.length >= 4 && password === confirmPassword;

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError('');

    if (mode === 'register') {
      const check = validateRegistrationForm({ fullName, phone, password, confirmPassword, birthDate });
      if (!check.ok) {
        setError(check.error);
        return;
      }

      setLoading(true);
      try {
        const res = await registerCustomer(check.payload);
        if (!res?.ok) {
          setError(res?.message || 'تعذر إنشاء الحساب. حاول مجدداً.');
          return;
        }
        onAuthenticated(res.token, res.customer);
      } catch (err) {
        setError(err.message || 'تعذر الاتصال بالخادم.');
      } finally {
        setLoading(false);
      }
      return;
    }

    // Login mode
    const cleanPhone = normalizePhone(phone);
    if (cleanPhone.length < 8 || !password) {
      setError('يرجى إدخال رقم الهاتف وكلمة المرور.');
      return;
    }

    setLoading(true);
    try {
      const res = await loginCustomer({ phone: cleanPhone, password });
      if (!res?.ok) {
        setError(res?.message || 'رقم الهاتف أو كلمة المرور غير صحيحة.');
        return;
      }
      onAuthenticated(res.token, res.customer);
    } catch (err) {
      setError(err.message || 'تعذر الاتصال بالخادم.');
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="min-h-screen flex items-center justify-center p-4 bg-gradient-to-b from-[#2B0810] via-[#1B050B] to-[#110306]">
      <div className="w-full max-w-md rounded-3xl bg-[#22070E]/95 border border-[#E6C49F]/20 shadow-[0_24px_70px_rgba(0,0,0,0.65)] p-6 relative overflow-hidden">
        <div className="absolute top-0 left-10 right-10 h-[2px] bg-gradient-to-r from-transparent via-[#E6C49F]/70 to-transparent" />

        {/* Brand Header */}
        <div className="text-center mb-6">
          <div className="w-20 h-20 mx-auto rounded-3xl bg-gradient-to-br from-[#E6C49F] via-[#B87D55] to-[#632531] p-[2px] shadow-lg mb-3">
            <div className="w-full h-full rounded-[22px] bg-[#1A050A] flex items-center justify-center overflow-hidden p-1">
              <img src="/logo.png" alt="ROMA Cafe" className="w-full h-full object-contain" />
            </div>
          </div>
          <h1 className="text-2xl font-black text-[#FAF5EE] tracking-wide flex items-center justify-center gap-1.5">
            <span>ROMA CLUB</span>
            <Sparkles className="w-4 h-4 text-[#E6C49F]" />
          </h1>
          <p className="text-xs text-[#E6C49F]/80 font-bold mt-1">
            بطاقتك الرقمية للنقاط والهدايا والعروض الحصرية في مقهى روما
          </p>
        </div>

        {/* Mode Switcher */}
        <div className="grid grid-cols-2 gap-2 p-1 rounded-2xl bg-[#150408] border border-[#E6C49F]/15 mb-5">
          <button
            type="button"
            onClick={() => { setMode('register'); setError(''); }}
            className={`py-2.5 rounded-xl text-xs font-extrabold transition-all ${
              mode === 'register'
                ? 'bg-[#E6C49F] text-[#22070E] shadow-md'
                : 'text-[#E6C49F]/75 hover:text-white'
            }`}
          >
            إنشاء كرت جديد
          </button>
          <button
            type="button"
            onClick={() => { setMode('login'); setError(''); }}
            className={`py-2.5 rounded-xl text-xs font-extrabold transition-all ${
              mode === 'login'
                ? 'bg-[#E6C49F] text-[#22070E] shadow-md'
                : 'text-[#E6C49F]/75 hover:text-white'
            }`}
          >
            تسجيل الدخول
          </button>
        </div>

        {error && (
          <div className="mb-4 p-3 rounded-2xl bg-red-950/70 border border-red-500/40 text-red-200 text-xs font-bold flex items-center gap-2">
            <AlertCircle className="w-4 h-4 shrink-0 text-red-400" />
            <span>{error}</span>
          </div>
        )}

        <form onSubmit={handleSubmit} className="space-y-3.5">
          {mode === 'register' && (
            <div>
              <label className="block text-xs font-bold text-[#E6C49F] mb-1">الاسم الكامل *</label>
              <div className="relative">
                <User className="w-4 h-4 text-[#E6C49F]/60 absolute right-3.5 top-1/2 -translate-y-1/2" />
                <input
                  type="text"
                  required
                  value={fullName}
                  onChange={(e) => setFullName(e.target.value)}
                  placeholder="مثال: أحمد محمد"
                  className="w-full pr-10 pl-3 py-3 rounded-2xl bg-[#140408] border border-[#E6C49F]/20 text-sm text-white placeholder-[#E6C49F]/35 focus:outline-none focus:border-[#E6C49F]"
                />
              </div>
            </div>
          )}

          <div>
            <label className="block text-xs font-bold text-[#E6C49F] mb-1">رقم الهاتف *</label>
            <div className="relative">
              <Phone className="w-4 h-4 text-[#E6C49F]/60 absolute right-3.5 top-1/2 -translate-y-1/2" />
              <input
                type="tel"
                inputMode="tel"
                required
                dir="ltr"
                value={phone}
                onChange={(e) => setPhone(e.target.value)}
                placeholder="059xxxxxxx"
                className="w-full pr-10 pl-3 py-3 rounded-2xl bg-[#140408] border border-[#E6C49F]/20 text-sm text-white text-right placeholder-[#E6C49F]/35 focus:outline-none focus:border-[#E6C49F]"
              />
            </div>
          </div>

          <div>
            <label className="block text-xs font-bold text-[#E6C49F] mb-1">كلمة المرور *</label>
            <div className="relative">
              <Lock className="w-4 h-4 text-[#E6C49F]/60 absolute right-3.5 top-1/2 -translate-y-1/2" />
              <input
                type={showPwd ? 'text' : 'password'}
                required
                minLength={4}
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder="4 أحرف أو أرقام على الأقل"
                className="w-full pr-10 pl-10 py-3 rounded-2xl bg-[#140408] border border-[#E6C49F]/20 text-sm text-white placeholder-[#E6C49F]/35 focus:outline-none focus:border-[#E6C49F]"
              />
              <button
                type="button"
                onClick={() => setShowPwd((v) => !v)}
                className="absolute left-3 top-1/2 -translate-y-1/2 text-[#E6C49F]/65 hover:text-white"
                aria-label="إظهار أو إخفاء كلمة المرور"
              >
                {showPwd ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
              </button>
            </div>
          </div>

          {mode === 'register' && (
            <>
              <div>
                <label className="block text-xs font-bold text-[#E6C49F] mb-1">تأكيد كلمة المرور *</label>
                <div className="relative">
                  <Lock className="w-4 h-4 text-[#E6C49F]/60 absolute right-3.5 top-1/2 -translate-y-1/2" />
                  <input
                    type={showPwd ? 'text' : 'password'}
                    required
                    minLength={4}
                    value={confirmPassword}
                    onChange={(e) => setConfirmPassword(e.target.value)}
                    placeholder="أعد كتابة كلمة المرور للتأكيد"
                    className={`w-full pr-10 pl-10 py-3 rounded-2xl bg-[#140408] border text-sm text-white placeholder-[#E6C49F]/35 focus:outline-none ${
                      confirmPassword.length > 0
                        ? passwordsMatch
                          ? 'border-emerald-500/70'
                          : 'border-red-500/70'
                        : 'border-[#E6C49F]/20 focus:border-[#E6C49F]'
                    }`}
                  />
                  {passwordsMatch && (
                    <CheckCircle2 className="w-4 h-4 text-emerald-400 absolute left-3 top-1/2 -translate-y-1/2" />
                  )}
                </div>
              </div>

              <div>
                <label className="block text-xs font-bold text-[#E6C49F] mb-1">
                  تاريخ الميلاد <span className="text-[#E6C49F]/60 font-semibold">(اختياري)</span>
                </label>
                <div className="relative">
                  <Calendar className="w-4 h-4 text-[#E6C49F]/60 absolute right-3.5 top-1/2 -translate-y-1/2 pointer-events-none" />
                  <input
                    type="date"
                    value={birthDate}
                    onChange={(e) => setBirthDate(e.target.value)}
                    className="w-full pr-10 pl-3 py-3 rounded-2xl bg-[#140408] border border-[#E6C49F]/20 text-sm text-white focus:outline-none focus:border-[#E6C49F]"
                  />
                </div>
                <p className="mt-1.5 text-[11px] leading-relaxed text-[#E6C49F]/85 bg-[#E6C49F]/10 border border-[#E6C49F]/20 rounded-xl px-3 py-2 font-semibold">
                  🎁 اختياري — نستخدم تاريخ ميلادك لإرسال هدية خاصة لك في عيد ميلادك، ويمكنك التسجيل بدونه بكل سهولة.
                </p>
              </div>
            </>
          )}

          <button
            type="submit"
            disabled={loading}
            className="w-full py-3.5 rounded-2xl bg-gradient-to-l from-[#E6C49F] to-[#C89362] text-[#22070E] font-black text-sm shadow-lg hover:brightness-105 active:scale-[0.99] transition-all disabled:opacity-50 flex items-center justify-center gap-2 mt-2"
          >
            <Coffee className="w-4 h-4" />
            <span>
              {loading
                ? 'جاري المعالجة...'
                : mode === 'register'
                ? 'إنشاء كرت ROMA الخاص بي'
                : 'دخول إلى كرتي'}
            </span>
          </button>
        </form>
      </div>
    </div>
  );
}
