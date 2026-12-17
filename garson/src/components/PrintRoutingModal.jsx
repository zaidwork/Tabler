import React, { useState } from 'react';
import { X, Printer, Utensils, Coffee, Receipt } from 'lucide-react';
import { sounds } from '../lib/audio';
import { formatItemDisplayName } from '../lib/orderHelpers';

const PRINTERS = [
  { id: 'kitchen', name: 'طابعة المطبخ / المعسل', icon: Utensils, desc: 'لإعداد الوجبات والساندويشات والأراجيل' },
  { id: 'bar', name: 'طابعة البار / المشروبات', icon: Coffee, desc: 'لتحضير القهوة والعصائر والموهيتو' },
  { id: 'cashier', name: 'طابعة الكاشير الرئيسية', icon: Receipt, desc: 'طباعة كبون طاولة عند المحاسب' },
  { id: 'all', name: 'طباعة في كافة الأقسام (تلقائي)', icon: Printer, desc: 'فرز المشروبات للبار والوجبات للمطبخ' }
];

export default function PrintRoutingModal({ table, items = [], onClose, onDispatchPrint }) {
  const [targetPrinter, setTargetPrinter] = useState('all');
  const [selectedItemIndices, setSelectedItemIndices] = useState(
    items.map((_, i) => i) // Default select all
  );
  const [isSending, setIsSending] = useState(false);

  const toggleItem = (idx) => {
    sounds.playTap();
    if (selectedItemIndices.includes(idx)) {
      setSelectedItemIndices(selectedItemIndices.filter(i => i !== idx));
    } else {
      setSelectedItemIndices([...selectedItemIndices, idx]);
    }
  };

  const handlePrint = async () => {
    setIsSending(true);
    const selectedItems = items.filter((_, i) => selectedItemIndices.includes(i));
    const ok = await onDispatchPrint(targetPrinter, selectedItems);
    setIsSending(false);
    if (ok) {
      onClose();
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-end sm:items-center justify-center p-0 sm:p-4 bg-black/75 backdrop-blur-sm animate-fade-in">
      <div className="w-full max-w-lg bg-[#1B0F06] border border-[#361E0D] rounded-t-3xl sm:rounded-3xl p-5 max-h-[90vh] overflow-y-auto shadow-2xl">
        
        {/* Header */}
        <div className="flex items-center justify-between pb-3 border-b border-[#361E0D] mb-4">
          <div className="flex items-center gap-2">
            <div className="w-8 h-8 rounded-xl bg-[#D4A373] text-[#120A04] flex items-center justify-center font-bold">
              <Printer className="w-4 h-4" />
            </div>
            <div>
              <h3 className="text-base font-black text-[#F5EBE0]">توجيه طباعة الطلب - طاولة {table?.number}</h3>
              <span className="text-xs text-[#DDB892]">اختر الطابعة المستهدفة والأصناف</span>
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

        {/* 1. Target Printer Selection */}
        <div className="mb-4">
          <label className="text-xs font-bold text-[#DDB892] block mb-2">اختر الطابعة:</label>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
            {PRINTERS.map((p) => {
              const Icon = p.icon;
              const isSelected = targetPrinter === p.id;
              return (
                <button
                  key={p.id}
                  onClick={() => {
                    sounds.playTap();
                    setTargetPrinter(p.id);
                  }}
                  className={`p-3 rounded-2xl border text-right transition-all flex items-start gap-2.5 touch-active ${
                    isSelected
                      ? 'bg-[#D4A373] text-[#120A04] border-[#D4A373] shadow-md font-bold'
                      : 'bg-[#251408] text-[#F5EBE0] border-[#42250F]'
                  }`}
                >
                  <Icon className={`w-5 h-5 shrink-0 mt-0.5 ${isSelected ? 'text-[#120A04]' : 'text-[#D4A373]'}`} />
                  <div>
                    <span className="text-xs font-black block">{p.name}</span>
                    <span className={`text-[10px] block leading-tight ${isSelected ? 'text-[#120A04]/80' : 'text-[#DDB892]/70'}`}>
                      {p.desc}
                    </span>
                  </div>
                </button>
              );
            })}
          </div>
        </div>

        {/* 2. Item Selection (Selective Print) */}
        <div className="mb-5">
          <div className="flex items-center justify-between mb-2">
            <label className="text-xs font-bold text-[#DDB892]">الأصناف المراد طباعتها:</label>
            <button
              onClick={() => {
                sounds.playTap();
                if (selectedItemIndices.length === items.length) {
                  setSelectedItemIndices([]);
                } else {
                  setSelectedItemIndices(items.map((_, i) => i));
                }
              }}
              className="text-xs text-[#D4A373] font-bold"
            >
              {selectedItemIndices.length === items.length ? 'إلغاء التحديد' : 'تحديد الكل'}
            </button>
          </div>

          <div className="space-y-1.5 max-h-48 overflow-y-auto pr-1">
            {items.map((item, idx) => {
              const isChecked = selectedItemIndices.includes(idx);
              const modifiersStr = Array.isArray(item.modifiers) ? item.modifiers.join(', ') : (item.modifiers || '');
              return (
                <div
                  key={idx}
                  onClick={() => toggleItem(idx)}
                  className={`p-2.5 rounded-xl border flex items-center justify-between cursor-pointer transition-all ${
                    isChecked
                      ? 'bg-amber-900/20 border-[#D4A373]/60 text-[#F5EBE0]'
                      : 'bg-[#251408]/50 border-[#42250F] text-[#DDB892]/50'
                  }`}
                >
                  <div className="flex items-start gap-2 flex-1">
                    <div className={`w-4 h-4 rounded-md flex items-center justify-center text-xs font-bold shrink-0 mt-0.5 ${
                      isChecked ? 'bg-[#D4A373] text-[#120A04]' : 'border border-[#42250F]'
                    }`}>
                      {isChecked && '✓'}
                    </div>
                    <div className="text-right">
                      <span className="text-xs font-bold block">
                        {formatItemDisplayName(item)}
                      </span>
                      {modifiersStr && (
                        <span className="text-[10px] text-[#D4A373] block mt-0.5 font-semibold">
                          [{modifiersStr}]
                        </span>
                      )}
                      {item.note && (
                        <span className="text-[10px] text-[#F5EBE0]/80 block mt-0.5 font-semibold">
                          📝 {item.note}
                        </span>
                      )}
                    </div>
                  </div>
                  <span className="text-xs font-black text-[#D4A373] shrink-0 mr-2">×{item.quantity}</span>
                </div>
              );
            })}
          </div>
        </div>

        {/* Submit Print Button */}
        <button
          disabled={isSending || selectedItemIndices.length === 0}
          onClick={handlePrint}
          className="w-full bg-[#D4A373] text-[#120A04] font-black py-3.5 px-4 rounded-2xl shadow-lg flex items-center justify-center gap-2 touch-active hover:bg-[#c99564] disabled:opacity-40"
        >
          <Printer className="w-5 h-5" />
          <span>{isSending ? 'جاري إرسال أمر الطباعة...' : `طباعة ${selectedItemIndices.length} أصناف الآن 🖨️`}</span>
        </button>

      </div>
    </div>
  );
}
