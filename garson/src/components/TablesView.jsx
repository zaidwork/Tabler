import React, { useState } from 'react';
import { Search, Clock, Utensils, CheckCircle2, AlertCircle } from 'lucide-react';
import { sounds } from '../lib/audio';

export default function TablesView({ tables, activeOrders, onSelectTable }) {
  const [search, setSearch] = useState('');

  // Filter tables by number
  const filteredTables = tables.filter(t => 
    search === '' || t.number.toString().includes(search.trim())
  );

  const getTableOrder = (table) => {
    if (table.status !== 'Occupied') return null;
    return activeOrders?.find(o => (o.table_id === table.id || o.table_number === table.number) && o.status === 'Active');
  };

  const occupiedCount = tables.filter(t => t.status === 'Occupied').length;
  const availableCount = tables.length - occupiedCount;

  const getElapsedMinutes = (occupiedSince) => {
    if (!occupiedSince) return null;
    const diff = Math.floor((new Date() - new Date(occupiedSince)) / 60000);
    return diff >= 0 ? diff : 0;
  };

  return (
    <div className="max-w-4xl mx-auto p-4 pb-20">
      
      {/* Top Stats Bar */}
      <div className="grid grid-cols-3 gap-2.5 mb-4">
        <div className="bg-[#1B0F06] border border-[#361E0D] rounded-2xl p-3 text-center">
          <span className="text-xs text-[#DDB892] font-semibold block">إجمالي الطاولات</span>
          <span className="text-xl font-black text-[#F5EBE0]">{tables.length}</span>
        </div>
        <div className="bg-[#1B0F06] border border-emerald-900/40 rounded-2xl p-3 text-center">
          <span className="text-xs text-emerald-400 font-semibold block">طاولات خالية</span>
          <span className="text-xl font-black text-emerald-400">{availableCount}</span>
        </div>
        <div className="bg-[#1B0F06] border border-amber-900/40 rounded-2xl p-3 text-center">
          <span className="text-xs text-[#E07A5F] font-semibold block">طاولات مشغولة</span>
          <span className="text-xl font-black text-[#E07A5F]">{occupiedCount}</span>
        </div>
      </div>

      {/* Search Input */}
      <div className="relative mb-4">
        <input
          type="text"
          inputMode="numeric"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          placeholder="ابحث عن رقم طاولة..."
          className="w-full bg-[#1B0F06] border border-[#361E0D] rounded-2xl py-3 pr-10 pl-4 text-sm text-[#F5EBE0] placeholder-[#DDB892]/50 focus:outline-none focus:border-[#D4A373]"
        />
        <Search className="w-4 h-4 text-[#DDB892] absolute right-3.5 top-3.5" />
      </div>

      {/* Tables Grid (3 columns on mobile, 4 on tablet/desktop) */}
      <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-3">
        {filteredTables.map((table) => {
          const isOccupied = table.status === 'Occupied';
          const order = getTableOrder(table);
          const orderItems = Array.isArray(order?.items_json) ? order.items_json : [];
          const itemCount = orderItems.reduce((sum, item) => sum + (Number(item.quantity) || 1), 0);
          const totalAmount = order?.total_amount || 0;
          const elapsed = getElapsedMinutes(table.occupied_since);

          return (
            <button
              key={table.id}
              onClick={() => {
                sounds.playTap();
                onSelectTable(table);
              }}
              className={`relative rounded-2xl p-4 border transition-all text-right touch-active flex flex-col justify-between min-h-[130px] ${
                isOccupied
                  ? 'bg-gradient-to-br from-[#2A1408] to-[#1B0F06] border-[#E07A5F]/60 pulsing-table shadow-lg'
                  : 'bg-[#1B0F06] border-[#361E0D] hover:border-[#D4A373]/50'
              }`}
            >
              {/* Header: Table Number & Status Pill */}
              <div className="flex items-center justify-between w-full">
                <span className="text-xl font-black text-[#F5EBE0]">
                  طاولة {table.number}
                </span>
                <span className={`text-[10px] font-bold px-2 py-0.5 rounded-full ${
                  isOccupied ? 'bg-[#E07A5F]/20 text-[#E07A5F]' : 'bg-emerald-500/20 text-emerald-400'
                }`}>
                  {isOccupied ? 'مشغولة' : 'خالية'}
                </span>
              </div>

              {/* Body: Order Summary if occupied */}
              {isOccupied ? (
                <div className="mt-2 space-y-1">
                  <div className="flex items-center justify-between text-xs text-[#DDB892]">
                    <span className="flex items-center gap-1">
                      <Utensils className="w-3 h-3 text-[#D4A373]" />
                      <span>{itemCount} أصناف</span>
                    </span>
                    <span className="font-black text-[#D4A373] text-sm">{Number(totalAmount).toFixed(2)} ₪</span>
                  </div>
                  {elapsed !== null && (
                    <div className="flex items-center gap-1 text-[11px] text-[#DDB892]/75">
                      <Clock className="w-3 h-3" />
                      <span>منذ {elapsed} دقيقة</span>
                    </div>
                  )}
                </div>
              ) : (
                <div className="mt-2 text-center text-xs text-emerald-400/80 flex items-center justify-center gap-1">
                  <CheckCircle2 className="w-3.5 h-3.5" />
                  <span>جاهزة لاستقبال الزبائن</span>
                </div>
              )}
            </button>
          );
        })}
      </div>

    </div>
  );
}
