import React, { useEffect, useRef, useState } from 'react';
import JsBarcode from 'jsbarcode';
import { Maximize2, X, Sparkles, Coffee } from 'lucide-react';
import { formatTierArabic } from '../lib/loyaltyHelpers';

function Code128Svg({ value, height = 74, width = 2.1, fontSize = 18 }) {
  const svgRef = useRef(null);

  useEffect(() => {
    if (!svgRef.current || !value) return;
    try {
      JsBarcode(svgRef.current, value, {
        format: 'CODE128',
        lineColor: '#000000',
        background: '#FFFFFF',
        width,
        height,
        displayValue: true,
        font: 'monospace',
        fontOptions: 'bold',
        fontSize,
        textMargin: 6,
        margin: 10,
      });
    } catch {
      // ignore invalid barcode render
    }
  }, [value, height, width, fontSize]);

  return <svg ref={svgRef} className="w-full max-w-[320px] h-auto mx-auto block" />;
}

export default function BarcodeCard({ customer }) {
  const [expanded, setExpanded] = useState(false);
  const tierInfo = formatTierArabic(customer?.tier);
  const cardCode = customer?.card_code || 'RM-000000';

  return (
    <>
      <section className="roma-card-shimmer rounded-3xl p-5 border border-[#E6C49F]/25 shadow-[0_18px_50px_rgba(0,0,0,0.55)] relative overflow-hidden">
        <div className="absolute -top-10 -left-10 w-36 h-36 rounded-full bg-[#E6C49F]/10 blur-2xl pointer-events-none" />

        {/* Card Top Row */}
        <div className="flex items-center justify-between gap-2 mb-4 relative z-10">
          <div className="flex items-center gap-2.5">
            <img
              src="/logo.png"
              alt="ROMA Cafe"
              className="w-11 h-11 rounded-2xl object-cover border border-[#E6C49F]/40 bg-[#18050A] p-0.5 shadow-md"
            />
            <div>
              <div className="flex items-center gap-1.5">
                <span className="text-base font-black tracking-wider text-[#FAF5EE]">ROMA CLUB</span>
                <Sparkles className="w-3.5 h-3.5 text-[#E6C49F]" />
              </div>
              <p className="text-[11px] text-[#E6C49F]/80 font-semibold">بطاقة العضوية والمكافآت الرقمية</p>
            </div>
          </div>

          <span className={`px-2.5 py-1 rounded-full text-[11px] font-extrabold border ${tierInfo.color}`}>
            {tierInfo.badge}
          </span>
        </div>

        {/* Member Name, Phone & VIP Permanent Auto-Discount Badge */}
        <div className="mb-4 relative z-10 flex items-end justify-between gap-2 flex-wrap">
          <div>
            <h2 className="text-xl font-black text-white leading-snug">{customer?.full_name}</h2>
            <p className="text-xs text-[#E6C49F]/75 font-semibold mt-0.5" dir="ltr">
              {customer?.phone}
            </p>
          </div>
          {customer?.auto_discount_type &&
            customer.auto_discount_type !== 'None' &&
            Number(customer.auto_discount_value) > 0 && (
              <span className="px-3 py-1 rounded-full text-[11px] font-black bg-emerald-500/20 text-emerald-200 border border-emerald-400/40 shadow-sm">
                🏷️ خصم دائم:{' '}
                {customer.auto_discount_type === 'Percent'
                  ? `${Number(customer.auto_discount_value)}%`
                  : `${Number(customer.auto_discount_value)} ₪`}
              </span>
            )}
        </div>

        {/* High-Contrast White Code 128 Barcode Box (Laser-Scanner Optimized!) */}
        <div
          onClick={() => setExpanded(true)}
          role="button"
          tabIndex={0}
          onKeyDown={(e) => e.key === 'Enter' && setExpanded(true)}
          className="bg-white rounded-2xl px-3 py-3.5 shadow-inner border-2 border-[#E6C49F]/50 cursor-pointer active:scale-[0.99] transition-transform relative z-10"
        >
          <Code128Svg value={cardCode} height={68} width={2.05} fontSize={17} />

          <div className="mt-2 pt-2 border-t border-neutral-200 flex items-center justify-between text-[11px] text-neutral-600 font-bold px-1">
            <span className="flex items-center gap-1">
              <Coffee className="w-3.5 h-3.5 text-[#722F37]" />
              أبرز الكرت للكاشير عند الحساب
            </span>
            <span className="flex items-center gap-1 text-[#722F37]">
              <Maximize2 className="w-3.5 h-3.5" />
              تكبير للمسح
            </span>
          </div>
        </div>
      </section>

      {/* Fullscreen High-Brightness Scanner Modal */}
      {expanded && (
        <div
          className="fixed inset-0 z-50 bg-white flex flex-col items-center justify-center p-6 text-neutral-900"
          onClick={() => setExpanded(false)}
        >
          <button
            type="button"
            onClick={() => setExpanded(false)}
            className="absolute top-6 left-6 w-11 h-11 rounded-full bg-neutral-100 border border-neutral-300 flex items-center justify-center text-neutral-800 shadow-sm"
            aria-label="إغلاق"
          >
            <X className="w-6 h-6" />
          </button>

          <p className="text-sm font-extrabold text-[#722F37] mb-1">ROMA Club — كرت الزبون</p>
          <h3 className="text-2xl font-black text-neutral-900 mb-6">{customer?.full_name}</h3>

          <div className="w-full max-w-md bg-white p-4 rounded-2xl border-2 border-neutral-200 shadow-sm" onClick={(e) => e.stopPropagation()}>
            <Code128Svg value={cardCode} height={110} width={2.6} fontSize={22} />
          </div>

          <p className="text-xs text-neutral-500 font-bold mt-6 text-center">
            قرّب شاشة الهاتف من ماسح الكاشير — اضغط في أي مكان للإغلاق
          </p>
        </div>
      )}
    </>
  );
}
