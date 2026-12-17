import React, { useState } from 'react';
import { Coffee, User, ArrowRight, LogOut, ShieldAlert, X } from 'lucide-react';
import { sounds } from '../lib/audio';

export default function Header({ 
  activeWaiter, 
  onLogout, 
  selectedTable, 
  onBackToTables, 
  isConnected, 
  activeOrderItemsCount
}) {
  const [showLogoutConfirm, setShowLogoutConfirm] = useState(false);

  const handleConfirmLogout = () => {
    sounds.playDelete();
    setShowLogoutConfirm(false);
    onLogout();
  };

  return (
    <>
      <header 
        className="sticky top-0 z-40 bg-[#1B0F06]/95 backdrop-blur-md border-b border-[#361E0D] pb-2.5 shadow-md transition-all"
        style={{
          paddingTop: 'max(10px, env(safe-area-inset-top, 10px))',
          paddingLeft: 'max(12px, env(safe-area-inset-left, 12px))',
          paddingRight: 'max(12px, env(safe-area-inset-right, 12px))',
        }}
      >
        <div className="max-w-4xl mx-auto flex items-center justify-between gap-1.5 sm:gap-3 w-full">
          
          {/* Left: Back Button or Brand Logo */}
          <div className="flex items-center gap-2 min-w-0 shrink-0">
            {selectedTable ? (
              <button
                type="button"
                onClick={() => {
                  sounds.playTap();
                  onBackToTables();
                }}
                className="shrink-0 flex items-center gap-1.5 px-3 py-1.5 sm:py-2 rounded-xl bg-[#251408] border border-[#42250F] text-[#D4A373] text-xs sm:text-sm font-bold touch-active hover:bg-[#361E0D] hover:border-[#D4A373]/50 shadow-sm active:scale-95 transition-all"
                title="الرجوع لقائمة الطاولات"
              >
                <ArrowRight className="w-4 h-4 shrink-0" />
                <span className="font-bold">الطاولات</span>
              </button>
            ) : (
              <div className="flex items-center gap-2 min-w-0">
                <div className="w-8 h-8 rounded-full bg-[#D4A373] flex items-center justify-center text-[#120A04] font-black shadow-md shrink-0">
                  <Coffee className="w-4 h-4" />
                </div>
                <div className="min-w-0">
                  <div className="flex items-center gap-1.5">
                    <h1 className="text-sm sm:text-base font-black text-[#F5EBE0] tracking-wide leading-tight truncate">ROMA Cafe</h1>
                    <span className="text-[9px] px-1.5 py-0.5 rounded-full bg-[#D4A373]/20 border border-[#D4A373]/40 text-[#D4A373] font-bold">v3.1</span>
                  </div>
                  <p className="text-[10px] text-[#DDB892] font-semibold hidden sm:block truncate">تطبيق الجارسون فائق السرعة</p>
                </div>
              </div>
            )}
          </div>

          {/* Center: Selected Table Badge (if in order mode) */}
          {selectedTable && (
            <div className="shrink-0 flex items-center gap-1.5 px-2.5 py-1 sm:px-3 sm:py-1 rounded-xl bg-[#D4A373] text-[#120A04] font-black text-xs sm:text-sm shadow-md">
              <span>طاولة {selectedTable.number}</span>
              {activeOrderItemsCount > 0 && (
                <span className="w-4 h-4 sm:w-5 sm:h-5 rounded-full bg-[#120A04] text-[#D4A373] text-[10px] sm:text-xs flex items-center justify-center font-bold">
                  {activeOrderItemsCount}
                </span>
              )}
            </div>
          )}

          {/* Right: Waiter Profile & Logout */}
          <div className="flex items-center gap-1.5 sm:gap-2 shrink-0">
            {/* Connection Status Indicator */}
            <div 
              title={isConnected ? "متصل بالسحابة" : "جاري إعادة الاتصال..."} 
              className={`w-2.5 h-2.5 rounded-full shrink-0 ${isConnected ? 'bg-emerald-500 shadow-[0_0_8px_#10b981]' : 'bg-amber-500 animate-pulse'}`}
            />

            {/* Waiter Name Display Badge (Compact on mobile to prevent overflow) */}
            <div className="flex items-center gap-1 sm:gap-1.5 px-2 py-1.5 sm:px-2.5 rounded-xl bg-[#251408] border border-[#42250F] text-[#F5EBE0] text-xs font-bold select-none max-w-[85px] sm:max-w-[140px]">
              <User className="w-3.5 h-3.5 text-[#D4A373] shrink-0" />
              <span className="truncate">{activeWaiter?.name || 'جارسون'}</span>
            </div>

            {/* Dedicated Logout Button with Confirmation - ALWAYS clearly visible & accessible on iPhone */}
            <button
              type="button"
              onClick={() => {
                sounds.playTap();
                setShowLogoutConfirm(true);
              }}
              className="shrink-0 flex items-center gap-1 px-2.5 py-1.5 sm:px-3 sm:py-2 rounded-xl bg-red-950/60 border border-red-900/70 text-[#E07A5F] text-xs font-bold touch-active hover:bg-red-900/80 hover:text-white transition-all active:scale-95 shadow-sm"
              title="تسجيل الخروج"
            >
              <LogOut className="w-3.5 h-3.5 shrink-0" />
              <span className="inline font-bold">خروج</span>
            </button>
          </div>

        </div>
      </header>

      {/* Logout Confirmation Modal */}
      {showLogoutConfirm && (
        <div className="fixed inset-0 bg-black/75 backdrop-blur-sm z-50 flex items-center justify-center p-4 animate-fade-in">
          <div className="bg-[#1B0F06] border border-[#361E0D] rounded-3xl p-6 max-w-xs w-full shadow-2xl text-center">
            
            {/* Warning Icon */}
            <div className="w-12 h-12 rounded-2xl bg-red-950/60 border border-red-900/60 text-[#E07A5F] flex items-center justify-center mx-auto mb-3">
              <LogOut className="w-6 h-6" />
            </div>

            <h3 className="text-base font-black text-[#F5EBE0] mb-1">تسجيل الخروج</h3>
            <p className="text-xs text-[#DDB892] mb-5">
              هل أنت متأكد من تسجيل الخروج لحساب <strong className="text-[#F5EBE0]">"{activeWaiter?.name}"</strong> والعودة لشاشة القفل؟
            </p>

            {/* Modal Buttons */}
            <div className="grid grid-cols-2 gap-2.5">
              <button
                onClick={handleConfirmLogout}
                className="py-2.5 rounded-xl bg-[#E07A5F] text-white font-bold text-xs touch-active hover:bg-red-600 transition-all active:scale-95 shadow-md"
              >
                نعم، تسجيل خروج
              </button>
              
              <button
                onClick={() => {
                  sounds.playTap();
                  setShowLogoutConfirm(false);
                }}
                className="py-2.5 rounded-xl bg-[#251408] border border-[#42250F] text-[#DDB892] font-bold text-xs touch-active hover:bg-[#361E0D] transition-all active:scale-95"
              >
                إلغاء
              </button>
            </div>

          </div>
        </div>
      )}
    </>
  );
}
