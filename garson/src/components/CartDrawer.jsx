import React, { useState } from 'react';
import { ShoppingBag, Trash2, Plus, Minus, Send, Printer, FileText, Sparkles, X, MessageSquare } from 'lucide-react';
import { sounds } from '../lib/audio';

export default function CartDrawer({
  table,
  items = [],
  generalNote = '',
  onUpdateGeneralNote,
  onUpdateQuantity,
  onRemoveItem,
  onSendToCashier,
  onOpenPrintModal,
  onCancelOrder,
  isSubmitting
}) {
  const [showCancelConfirm, setShowCancelConfirm] = useState(false);

  const total = items.reduce(
    (sum, item) => sum + Number((item.unitPrice || item.price || 0) * item.quantity),
    0
  );

  const totalItemsCount = items.reduce((sum, item) => sum + item.quantity, 0);

  const handleConfirmCancel = () => {
    sounds.playDelete();
    setShowCancelConfirm(false);
    if (onCancelOrder) onCancelOrder();
  };

  return (
    <>
      <div 
        className="fixed bottom-0 left-0 right-0 z-40 bg-[#1B0F06]/98 backdrop-blur-xl border-t border-[#361E0D] shadow-2xl transition-all"
        style={{
          paddingBottom: 'max(8px, env(safe-area-inset-bottom, 8px))',
          paddingLeft: 'max(12px, env(safe-area-inset-left, 12px))',
          paddingRight: 'max(12px, env(safe-area-inset-right, 12px))',
        }}
      >
        
        {/* 1. Header Bar: Table Number, Total Count, and Total Amount */}
        <div className="max-w-4xl mx-auto px-4 py-2.5 flex items-center justify-between border-b border-[#361E0D]/60">
          <div className="flex items-center gap-2">
            <div className="w-8 h-8 rounded-xl bg-[#D4A373] text-[#120A04] flex items-center justify-center font-black text-sm shadow-md">
              <ShoppingBag className="w-4 h-4" />
            </div>
            <div>
              <span className="text-xs font-bold text-[#F5EBE0]">
                طلب طاولة <strong className="text-[#D4A373] text-sm">{table?.number}</strong>
              </span>
              <span className="text-[10px] text-[#DDB892] mr-2">
                ({totalItemsCount} {totalItemsCount === 1 ? 'صنف' : 'أصناف'})
              </span>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <span className="text-xs text-[#DDB892] font-semibold">المجموع:</span>
            <span className="text-lg font-black text-[#D4A373] bg-[#251408] px-2.5 py-0.5 rounded-xl border border-[#42250F]">
              {total.toFixed(2)} ₪
            </span>
          </div>
        </div>

        {/* 2. Order Items List (Scrollable if multiple items) */}
        {items.length > 0 && (
          <div className="max-w-4xl mx-auto px-4 py-2 max-h-48 overflow-y-auto space-y-2 divide-y divide-[#361E0D]/40">
            {items.map((item, idx) => (
              <div key={idx} className="pt-2 first:pt-0 flex items-center justify-between gap-3 text-right">
                
                {/* Item Details */}
                <div className="flex-1 min-w-0">
                  <div className="flex items-center gap-1.5">
                    <span className="font-bold text-xs text-[#F5EBE0] truncate">
                      {item.nameAr}
                    </span>
                    {item.sizeName && (
                      <span className="text-[10px] bg-[#D4A373]/20 text-[#D4A373] px-1.5 py-0.2 rounded font-bold">
                        {item.sizeName}
                      </span>
                    )}
                    <span className="text-[11px] font-black text-[#D4A373] mr-auto">
                      {Number((item.unitPrice || item.price) * item.quantity).toFixed(2)} ₪
                    </span>
                  </div>

                  {/* Modifiers */}
                  {item.modifiers && item.modifiers.length > 0 && (
                    <div className="flex flex-wrap gap-1 mt-0.5">
                      {item.modifiers.map((m, mIdx) => (
                        <span key={mIdx} className="text-[9px] bg-[#1B0F06] text-[#DDB892] px-1.5 py-0.2 rounded border border-[#361E0D]">
                          {m}
                        </span>
                      ))}
                    </div>
                  )}

                  {/* Item Specific Note */}
                  {item.note && (
                    <p className="text-[10px] text-[#E9C46A] mt-0.5 font-medium italic truncate">
                      📝 {item.note}
                    </p>
                  )}
                </div>

                {/* Quantity Controls & Delete */}
                <div className="flex items-center gap-1.5 shrink-0">
                  <div className="flex items-center gap-1 bg-[#120A04] border border-[#361E0D] rounded-xl p-0.5">
                    <button
                      type="button"
                      onClick={() => {
                        sounds.playTap();
                        onUpdateQuantity(idx, item.quantity - 1);
                      }}
                      className="w-6 h-6 rounded-lg bg-[#251408] text-[#DDB892] flex items-center justify-center touch-active active:scale-95"
                    >
                      <Minus className="w-3 h-3" />
                    </button>
                    <span className="w-5 text-center text-xs font-black text-[#F5EBE0]">{item.quantity}</span>
                    <button
                      type="button"
                      onClick={() => {
                        sounds.playTap();
                        onUpdateQuantity(idx, item.quantity + 1);
                      }}
                      className="w-6 h-6 rounded-lg bg-[#251408] text-[#DDB892] flex items-center justify-center touch-active active:scale-95"
                    >
                      <Plus className="w-3 h-3" />
                    </button>
                  </div>

                  <button
                    type="button"
                    onClick={() => {
                      sounds.playDelete();
                      onRemoveItem(idx);
                    }}
                    className="w-7 h-7 rounded-xl bg-red-950/40 text-[#E07A5F] border border-red-900/40 flex items-center justify-center touch-active hover:bg-red-900/60 active:scale-95"
                    title="حذف الصنف"
                  >
                    <Trash2 className="w-3.5 h-3.5" />
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}

        {/* 3. General Order Note Input (الملاحظة العامة على الطلب / الفاتورة) */}
        <div className="max-w-4xl mx-auto px-4 py-1.5 border-t border-[#361E0D]/50 bg-[#140B04]">
          <div className="relative flex items-center">
            <MessageSquare className="w-3.5 h-3.5 text-[#D4A373] absolute right-3 pointer-events-none" />
            <input
              type="text"
              value={generalNote}
              onChange={(e) => onUpdateGeneralNote && onUpdateGeneralNote(e.target.value)}
              placeholder="ملاحظة عامة على الطلب (مثال: طردي، استعجال، بدون سكر...)"
              className="w-full bg-[#1B0F06] border border-[#361E0D] rounded-xl py-1.5 pr-8 pl-3 text-xs text-[#F5EBE0] placeholder-[#DDB892]/40 focus:outline-none focus:border-[#D4A373] transition-all"
            />
          </div>
        </div>

        {/* 4. Action Buttons Footer */}
        <div className="max-w-4xl mx-auto p-3 flex items-center gap-2">
          
          {/* Cancel Order / Free Table Button */}
          {onCancelOrder && (
            <button
              type="button"
              disabled={isSubmitting}
              onClick={() => {
                sounds.playTap();
                setShowCancelConfirm(true);
              }}
              className="flex items-center justify-center gap-1.5 px-3 py-3 rounded-2xl bg-red-950/40 border border-red-900/50 text-[#E07A5F] text-xs font-bold touch-active hover:bg-red-900/60 active:scale-95 shrink-0"
              title="إلغاء وحذف طلب الطاولة بالكامل"
            >
              <Trash2 className="w-4 h-4" />
              <span className="hidden sm:inline">إلغاء الطلب</span>
            </button>
          )}

          {/* Kitchen / Bar Print Modal Button */}
          {onOpenPrintModal && (
            <button
              type="button"
              disabled={items.length === 0 || isSubmitting}
              onClick={() => {
                sounds.playTap();
                onOpenPrintModal();
              }}
              className="flex items-center justify-center gap-1.5 px-3.5 py-3 rounded-2xl bg-[#251408] border border-[#42250F] text-[#DDB892] text-xs font-bold touch-active hover:bg-[#361E0D] disabled:opacity-40 disabled:cursor-not-allowed active:scale-95 shrink-0"
              title="طباعة وتحضير مباشر للمطبخ والبار"
            >
              <Printer className="w-4 h-4" />
              <span className="hidden sm:inline">توجيه طباعة</span>
            </button>
          )}

          {/* Send to Cashier Main Button */}
          <button
            type="button"
            disabled={items.length === 0 || isSubmitting}
            onClick={() => {
              sounds.playSuccess();
              onSendToCashier();
            }}
            className="flex-1 py-3 px-4 rounded-2xl bg-gradient-to-r from-[#D4A373] via-[#C28C58] to-[#8C6239] text-[#120A04] font-black text-sm flex items-center justify-center gap-2 shadow-lg shadow-[#D4A373]/20 touch-active hover:brightness-110 active:scale-98 transition-all disabled:opacity-40 disabled:cursor-not-allowed"
          >
            {isSubmitting ? (
              <div className="w-5 h-5 border-2 border-[#120A04] border-t-transparent rounded-full animate-spin" />
            ) : (
              <>
                <Send className="w-4 h-4" />
                <span>إرسال وتثبيت الطلب للكاشير ({total.toFixed(2)} ₪)</span>
              </>
            )}
          </button>

        </div>

      </div>

      {/* Cancel Order Confirmation Modal */}
      {showCancelConfirm && (
        <div className="fixed inset-0 bg-black/80 backdrop-blur-sm z-50 flex items-center justify-center p-4 animate-fade-in">
          <div className="bg-[#1B0F06] border border-[#361E0D] rounded-3xl p-6 max-w-xs w-full shadow-2xl text-center">
            
            <div className="w-12 h-12 rounded-2xl bg-red-950/60 border border-red-900/60 text-[#E07A5F] flex items-center justify-center mx-auto mb-3">
              <Trash2 className="w-6 h-6" />
            </div>

            <h3 className="text-base font-black text-[#F5EBE0] mb-1">إلغاء الطلب وإخلاء الطاولة</h3>
            <p className="text-xs text-[#DDB892] mb-5">
              هل أنت متأكد من إلغاء طلب <strong className="text-[#F5EBE0]">طاولة {table?.number}</strong> وإخلائها تماماً؟
            </p>

            <div className="grid grid-cols-2 gap-2.5">
              <button
                type="button"
                onClick={handleConfirmCancel}
                className="py-2.5 rounded-xl bg-[#E07A5F] text-white font-bold text-xs touch-active hover:bg-red-600 transition-all active:scale-95 shadow-md"
              >
                نعم، إلغاء الطلب
              </button>
              
              <button
                type="button"
                onClick={() => setShowCancelConfirm(false)}
                className="py-2.5 rounded-xl bg-[#251408] border border-[#42250F] text-[#DDB892] font-bold text-xs touch-active hover:bg-[#361E0D] transition-all active:scale-95"
              >
                تراجع
              </button>
            </div>

          </div>
        </div>
      )}
    </>
  );
}
