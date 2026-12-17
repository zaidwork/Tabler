import React, { useState, useEffect } from 'react';
import { Search, Clock, Utensils, CheckCircle2, LayoutGrid, ArrowUpRight, ArrowDownRight, Sun } from 'lucide-react';
import { sounds } from '../lib/audio';

export default function TablesView({ tables, activeOrders, onSelectTable }) {
  const [search, setSearch] = useState('');
  const [selectedZone, setSelectedZone] = useState('all');
  const [nowMs, setNowMs] = useState(() => Date.now());

  // Tick every 60s so occupied duration badges stay live
  useEffect(() => {
    const id = setInterval(() => setNowMs(Date.now()), 60000);
    return () => clearInterval(id);
  }, []);

  // Zone counts
  const upperCount = tables.filter(t => t.number >= 1 && t.number <= 20).length;
  const lowerCount = tables.filter(t => t.number >= 21 && t.number <= 25).length;
  const outdoorCount = tables.filter(t => t.number >= 26).length;

  // Filter tables by search and zone
  const filteredTables = tables.filter(t => {
    const matchesSearch = search === '' || t.number.toString().includes(search.trim());
    if (!matchesSearch) return false;
    if (selectedZone === 'upper') return t.number >= 1 && t.number <= 20;
    if (selectedZone === 'lower') return t.number >= 21 && t.number <= 25;
    if (selectedZone === 'outdoor') return t.number >= 26;
    return true;
  });

  const getTableOrder = (table) => {
    if (table.status !== 'Occupied') return null;
    return activeOrders?.find(o => o.table_number === table.number && o.status === 'Active');
  };

  const occupiedCount = tables.filter(t => t.status === 'Occupied').length;
  const availableCount = tables.length - occupiedCount;

  const getElapsedMinutes = (occupiedSince) => {
    if (!occupiedSince) return null;
    const diff = Math.floor((nowMs - new Date(occupiedSince).getTime()) / 60000);
    return Number.isFinite(diff) && diff >= 0 ? diff : 0;
  };

  const getZoneInfo = (tableNumber) => {
    if (tableNumber <= 20) {
      return {
        name: 'علوي',
        fullName: 'الطابق العلوي',
        icon: ArrowUpRight,
        colorClass: 'text-amber-400',
        badgeBg: 'bg-amber-400/10 border-amber-400/20'
      };
    } else if (tableNumber <= 25) {
      return {
        name: 'سفلي',
        fullName: 'الطابق السفلي',
        icon: ArrowDownRight,
        colorClass: 'text-cyan-400',
        badgeBg: 'bg-cyan-400/10 border-cyan-400/20'
      };
    } else {
      return {
        name: 'برا',
        fullName: 'الجلسات الخارجية',
        icon: Sun,
        colorClass: 'text-emerald-400',
        badgeBg: 'bg-emerald-400/10 border-emerald-400/20'
      };
    }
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
      <div className="relative mb-3">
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

      {/* Zone Filter Tabs (Vector Icons) */}
      <div className="flex items-center gap-2 mb-4 overflow-x-auto pb-1 scrollbar-none">
        {/* All */}
        <button
          onClick={() => {
            sounds.playTap();
            setSelectedZone('all');
          }}
          className={`flex items-center gap-1.5 px-3.5 py-2 rounded-xl text-xs font-bold transition-all whitespace-nowrap border ${
            selectedZone === 'all'
              ? 'bg-[#C5A059] text-[#1B0F06] border-[#C5A059] shadow-md shadow-[#C5A059]/20'
              : 'bg-[#1B0F06] text-[#DDB892] border-[#361E0D] hover:border-[#D4A373]/50'
          }`}
        >
          <LayoutGrid className="w-3.5 h-3.5" />
          <span>الكل ({tables.length})</span>
        </button>

        {/* Upper Floor */}
        <button
          onClick={() => {
            sounds.playTap();
            setSelectedZone('upper');
          }}
          className={`flex items-center gap-1.5 px-3.5 py-2 rounded-xl text-xs font-bold transition-all whitespace-nowrap border ${
            selectedZone === 'upper'
              ? 'bg-[#C5A059] text-[#1B0F06] border-[#C5A059] shadow-md shadow-[#C5A059]/20'
              : 'bg-[#1B0F06] text-[#DDB892] border-[#361E0D] hover:border-[#D4A373]/50'
          }`}
        >
          <ArrowUpRight className="w-3.5 h-3.5" />
          <span>الطابق العلوي ({upperCount})</span>
        </button>

        {/* Lower Floor */}
        <button
          onClick={() => {
            sounds.playTap();
            setSelectedZone('lower');
          }}
          className={`flex items-center gap-1.5 px-3.5 py-2 rounded-xl text-xs font-bold transition-all whitespace-nowrap border ${
            selectedZone === 'lower'
              ? 'bg-[#C5A059] text-[#1B0F06] border-[#C5A059] shadow-md shadow-[#C5A059]/20'
              : 'bg-[#1B0F06] text-[#DDB892] border-[#361E0D] hover:border-[#D4A373]/50'
          }`}
        >
          <ArrowDownRight className="w-3.5 h-3.5" />
          <span>الطابق السفلي ({lowerCount})</span>
        </button>

        {/* Outdoor */}
        <button
          onClick={() => {
            sounds.playTap();
            setSelectedZone('outdoor');
          }}
          className={`flex items-center gap-1.5 px-3.5 py-2 rounded-xl text-xs font-bold transition-all whitespace-nowrap border ${
            selectedZone === 'outdoor'
              ? 'bg-[#C5A059] text-[#1B0F06] border-[#C5A059] shadow-md shadow-[#C5A059]/20'
              : 'bg-[#1B0F06] text-[#DDB892] border-[#361E0D] hover:border-[#D4A373]/50'
          }`}
        >
          <Sun className="w-3.5 h-3.5" />
          <span>برا ({outdoorCount})</span>
        </button>
      </div>

      {/* Tables Grid */}
      <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-3">
        {filteredTables.map((table) => {
          const isOccupied = table.status === 'Occupied';
          const order = getTableOrder(table);
          const orderItems = Array.isArray(order?.items_json) ? order.items_json : [];
          const itemCount = orderItems.reduce((sum, item) => sum + (Number(item.quantity) || 1), 0);
          const totalAmount = order?.total_amount || 0;
          const elapsed = getElapsedMinutes(table.occupied_since);
          const zone = getZoneInfo(table.number);
          const ZoneIcon = zone.icon;

          return (
            <button
              key={table.id}
              onClick={() => {
                sounds.playTap();
                onSelectTable(table);
              }}
              className={`relative rounded-2xl p-4 border transition-all text-right touch-active flex flex-col justify-between min-h-[135px] ${
                isOccupied
                  ? 'bg-gradient-to-br from-[#2A1408] to-[#1B0F06] border-[#E07A5F]/60 pulsing-table shadow-lg'
                  : 'bg-[#1B0F06] border-[#361E0D] hover:border-[#D4A373]/50'
              }`}
            >
              {/* Header: Table Number & Status Pill */}
              <div className="flex items-center justify-between w-full">
                <div className="flex items-center gap-2">
                  <span className="text-xl font-black text-[#F5EBE0]">
                    طاولة {table.number}
                  </span>
                  {/* Zone Badge with Vector Icon */}
                  <span className={`inline-flex items-center gap-1 text-[10px] font-bold px-2 py-0.5 rounded-md border ${zone.badgeBg} ${zone.colorClass}`}>
                    <ZoneIcon className="w-3 h-3" />
                    <span>{zone.name}</span>
                  </span>
                </div>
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
