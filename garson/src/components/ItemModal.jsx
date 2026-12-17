import React, { useState, useEffect } from 'react';
import { X, Plus, Minus, Check } from 'lucide-react';
import { sounds } from '../lib/audio';
import { buildOrderItem } from '../lib/orderHelpers';

const DEFAULT_MODIFIERS = [
  'بدون سكر', 'سكر وسط', 'سكر زيادة', 'حليب إضافي', 'حليب شوفان',
  'حليب لوز', 'ثلج إضافي', 'بدون ثلج', 'معسل خفيف', 'معسل ثقيل'
];

const getSizeName = (s) => (s ? (s.name || s.nameAr || s.Name || s.NameAr || '') : '');
const getSizePrice = (s) => (s ? Number(s.price ?? s.Price ?? 0) : 0);

export default function ItemModal({ product, onClose, onAddToCart }) {
  const sizes = Array.isArray(product?.sizes) ? product.sizes : [];
  const availableModifiers =
    Array.isArray(product?.modifiers) && product.modifiers.length > 0
      ? product.modifiers
      : DEFAULT_MODIFIERS;

  // All hooks declared unconditionally before any early return (React Rules of Hooks)
  const [selectedSize, setSelectedSize] = useState(() => (sizes.length > 0 ? sizes[0] : null));
  const [selectedModifiers, setSelectedModifiers] = useState([]);
  const [quantity, setQuantity] = useState(1);
  const [customNote, setCustomNote] = useState('');

  useEffect(() => {
    const prodSizes = Array.isArray(product?.sizes) ? product.sizes : [];
    setSelectedSize(prodSizes.length > 0 ? prodSizes[0] : null);
    setSelectedModifiers([]);
    setQuantity(1);
    setCustomNote('');
  }, [product?.id]);

  if (!product) return null;

  const unitPrice = selectedSize ? getSizePrice(selectedSize) : Number(product.price ?? 0);
  const totalPrice = unitPrice * quantity;

  const toggleModifier = (mod) => {
    sounds.playTap();
    setSelectedModifiers((prev) =>
      prev.includes(mod) ? prev.filter((m) => m !== mod) : [...prev, mod]
    );
  };

  const handleConfirm = () => {
    sounds.playAdd();
    const orderItem = buildOrderItem(product, selectedSize, selectedModifiers, quantity, customNote);
    onAddToCart(orderItem);
    onClose();
  };

  return (
    <div className="fixed inset-0 z-50 flex items-end sm:items-center justify-center p-0 sm:p-4 bg-black/75 backdrop-blur-sm animate-fade-in">
      <div className="w-full max-w-lg bg-[#1B0F06] border border-[#361E0D] rounded-t-3xl sm:rounded-3xl p-5 max-h-[90vh] overflow-y-auto shadow-2xl">
        {/* Modal Header */}
        <div className="flex items-center justify-between pb-3 border-b border-[#361E0D] mb-4">
          <div>
            <h3 className="text-lg font-black text-[#F5EBE0]">{product.nameAr}</h3>
            <span className="text-xs text-[#DDB892] font-semibold">{Number(unitPrice).toFixed(2)} ₪ للصنف</span>
          </div>
          <button
            type="button"
            onClick={() => {
              sounds.playTap();
              onClose();
            }}
            className="w-8 h-8 rounded-full bg-[#251408] border border-[#42250F] text-[#DDB892] flex items-center justify-center touch-active"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* 1. Size Selection */}
        {sizes.length > 0 && (
          <div className="mb-4">
            <label className="text-xs font-bold text-[#DDB892] block mb-2">اختر الحجم:</label>
            <div className="grid grid-cols-3 gap-2">
              {sizes.map((s, idx) => {
                const sName = getSizeName(s);
                const sPrice = getSizePrice(s);
                const isSelected = getSizeName(selectedSize) === sName;
                return (
                  <button
                    key={idx}
                    type="button"
                    onClick={() => {
                      sounds.playTap();
                      setSelectedSize(s);
                    }}
                    className={`py-2 px-3 rounded-xl border text-center transition-all touch-active ${
                      isSelected
                        ? 'bg-[#D4A373] text-[#120A04] border-[#D4A373] font-black shadow-md'
                        : 'bg-[#251408] text-[#F5EBE0] border-[#42250F]'
                    }`}
                  >
                    <span className="text-xs font-bold block">{sName}</span>
                    <span className="text-[11px] opacity-80">{Number(sPrice).toFixed(2)} ₪</span>
                  </button>
                );
              })}
            </div>
          </div>
        )}

        {/* 2. Modifiers Selection */}
        <div className="mb-4">
          <label className="text-xs font-bold text-[#DDB892] block mb-2">إضافات وتفضيلات:</label>
          <div className="flex flex-wrap gap-1.5">
            {availableModifiers.map((mod, idx) => {
              const isSelected = selectedModifiers.includes(mod);
              return (
                <button
                  key={idx}
                  type="button"
                  onClick={() => toggleModifier(mod)}
                  className={`px-3 py-1.5 rounded-xl border text-xs font-bold transition-all flex items-center gap-1 touch-active ${
                    isSelected
                      ? 'bg-amber-600/30 text-[#D4A373] border-[#D4A373]'
                      : 'bg-[#251408] text-[#DDB892] border-[#42250F]'
                  }`}
                >
                  {isSelected && <Check className="w-3 h-3 text-[#D4A373]" />}
                  <span>{mod}</span>
                </button>
              );
            })}
          </div>
        </div>

        {/* 3. Custom Note */}
        <div className="mb-5">
          <label className="text-xs font-bold text-[#DDB892] block mb-1.5">ملاحظة خاصة بالطلب:</label>
          <input
            type="text"
            value={customNote}
            onChange={(e) => setCustomNote(e.target.value)}
            placeholder="مثال: خفيف حلا، بدون كريمة، تسخين زيادة..."
            className="w-full bg-[#251408] border border-[#42250F] rounded-xl py-2.5 px-3 text-xs text-[#F5EBE0] placeholder-[#DDB892]/40 focus:outline-none focus:border-[#D4A373]"
          />
        </div>

        {/* 4. Quantity Selector & Confirm Button */}
        <div className="flex items-center gap-3 pt-3 border-t border-[#361E0D]">
          <div className="flex items-center gap-2 bg-[#251408] border border-[#42250F] rounded-2xl p-1">
            <button
              type="button"
              onClick={() => {
                if (quantity > 1) {
                  sounds.playTap();
                  setQuantity((q) => q - 1);
                }
              }}
              className="w-8 h-8 rounded-xl bg-[#1B0F06] text-[#DDB892] flex items-center justify-center touch-active"
            >
              <Minus className="w-4 h-4" />
            </button>
            <span className="w-7 text-center font-black text-sm text-[#F5EBE0]">{quantity}</span>
            <button
              type="button"
              onClick={() => {
                sounds.playTap();
                setQuantity((q) => q + 1);
              }}
              className="w-8 h-8 rounded-xl bg-[#1B0F06] text-[#DDB892] flex items-center justify-center touch-active"
            >
              <Plus className="w-4 h-4" />
            </button>
          </div>

          <button
            type="button"
            onClick={handleConfirm}
            className="flex-1 bg-[#D4A373] text-[#120A04] font-black py-3 px-4 rounded-2xl shadow-lg flex items-center justify-between touch-active hover:bg-[#c99564]"
          >
            <span>إضافة للطلب</span>
            <span className="text-sm">{Number(totalPrice).toFixed(2)} ₪</span>
          </button>
        </div>
      </div>
    </div>
  );
}
