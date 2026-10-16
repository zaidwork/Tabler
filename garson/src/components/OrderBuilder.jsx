import React, { useState, useMemo, useRef } from 'react';
import { Search, Plus, Coffee, Sparkles, X, ChevronDown, Grid, Layers, Flame, SlidersHorizontal } from 'lucide-react';
import { sounds } from '../lib/audio';

// Helper to get category emoji for instant beautiful fallback
function getCategoryEmoji(nameAr = '', categoryName = '') {
  const text = `${nameAr} ${categoryName}`.toLowerCase();
  if (text.includes('برجر')) return '🍔';
  if (text.includes('بيتزا')) return '🍕';
  if (text.includes('بطاطا') || text.includes('ودجز')) return '🍟';
  if (text.includes('كيك') || text.includes('حلو') || text.includes('تشيز') || text.includes('دوناتس') || text.includes('تيراميسو')) return '🍰';
  if (text.includes('عصير') || text.includes('سموذي') || text.includes('موهيتو') || text.includes('كوكتيل')) return '🍹';
  if (text.includes('شاي') || text.includes('كرك') || text.includes('يانسون') || text.includes('زهورات')) return '🫖';
  if (text.includes('ايس') || text.includes('آيس') || text.includes('فرابيه')) return '🥤';
  if (text.includes('سلط')) return '🥗';
  if (text.includes('ساندويش') || text.includes('توست') || text.includes('فاهيتا') || text.includes('كرواسون')) return '🥪';
  if (text.includes('معسل') || text.includes('شيشة') || text.includes('ارجيله')) return '💨';
  if (text.includes('فطور') || text.includes('بيض') || text.includes('اومليت') || text.includes('شكشوكة') || text.includes('فول') || text.includes('حمص')) return '🍳';
  return '☕';
}

// Ultra-fast resilient product thumbnail with fallback
function ProductThumbnail({ imagePath, nameAr, categoryName }) {
  const [hasError, setHasError] = useState(false);
  const [isLoaded, setIsLoaded] = useState(false);

  const isValidUrl = useMemo(() => {
    if (!imagePath || typeof imagePath !== 'string') return false;
    const trimmed = imagePath.trim();
    return trimmed.startsWith('http://') || trimmed.startsWith('https://') || trimmed.startsWith('data:');
  }, [imagePath]);

  const optimizedSrc = useMemo(() => {
    if (!isValidUrl) return null;
    if (imagePath.includes('images.unsplash.com')) {
      try {
        const qIdx = imagePath.indexOf('?');
        const base = qIdx > 0 ? imagePath.substring(0, qIdx) : imagePath;
        return `${base}?q=70&w=140&auto=format&fit=crop`;
      } catch (e) {
        return imagePath;
      }
    }
    return imagePath;
  }, [imagePath, isValidUrl]);

  if (!isValidUrl || hasError || !optimizedSrc) {
    const emoji = getCategoryEmoji(nameAr, categoryName);
    return (
      <div className="w-full h-full flex items-center justify-center text-xl bg-[#251408] select-none">
        <span>{emoji}</span>
      </div>
    );
  }

  return (
    <div className="relative w-full h-full overflow-hidden bg-[#251408] flex items-center justify-center">
      {!isLoaded && (
        <div className="absolute inset-0 bg-[#251408] animate-pulse flex items-center justify-center text-sm opacity-50">
          ☕
        </div>
      )}
      <img
        src={optimizedSrc}
        alt={nameAr}
        loading="lazy"
        decoding="async"
        onLoad={() => setIsLoaded(true)}
        onError={() => setHasError(true)}
        className={`w-full h-full object-cover transition-all duration-300 group-hover:scale-110 ${
          isLoaded ? 'opacity-100' : 'opacity-0'
        }`}
      />
    </div>
  );
}

// Helper function to normalize Arabic text for ultra-smart fuzzy search
function normalizeArabic(text) {
  if (!text) return '';
  return text
    .toString()
    .replace(/[\u064B-\u065F]/g, '') // Remove Harakat / Tashkeel
    .replace(/[أإآ]/g, 'ا')
    .replace(/ة/g, 'ه')
    .replace(/ى/g, 'ي')
    .replace(/ؤ/g, 'و')
    .replace(/ئ/g, 'ي')
    .toLowerCase()
    .trim();
}

export default function OrderBuilder({
  categories = [],
  products = [],
  outOfStockIds = [],
  onSelectProduct
}) {
  const [selectedCategoryId, setSelectedCategoryId] = useState(0); // 0 = All
  const [search, setSearch] = useState('');
  const [showCategoryGrid, setShowCategoryGrid] = useState(false);
  const searchInputRef = useRef(null);

  // 1. Normalize Categories
  const normCategories = useMemo(() => {
    return categories.map((c) => ({
      id: c.id ?? c.Id,
      nameAr: c.nameAr || c.NameAr || '',
      icon: c.icon || c.Icon || '☕'
    }));
  }, [categories]);

  // 2. Normalize Products with Sizes and Modifiers
  const normProducts = useMemo(() => {
    return products.map((p) => {
      let sizes = p.sizes || p.Sizes || [];
      if (typeof sizes === 'string') {
        try { sizes = JSON.parse(sizes); } catch (e) { sizes = []; }
      }
      let modifiers = p.modifiers || p.Modifiers || [];
      if (typeof modifiers === 'string') {
        try {
          modifiers = modifiers.startsWith('[') ? JSON.parse(modifiers) : modifiers.split(/[,،]/).map(s => s.trim()).filter(Boolean);
        } catch (e) { modifiers = []; }
      }
      return {
        id: p.id ?? p.Id,
        nameAr: p.nameAr || p.NameAr || '',
        price: Number(p.price ?? p.Price ?? 0),
        categoryId: p.categoryId ?? p.CategoryId ?? 0,
        imagePath: p.imagePath || p.ImagePath || null,
        sizes: Array.isArray(sizes) ? sizes : [],
        modifiers: Array.isArray(modifiers) ? modifiers : []
      };
    });
  }, [products]);

  // Count items per category
  const categoryCounts = useMemo(() => {
    const counts = {};
    normProducts.forEach(p => {
      counts[p.categoryId] = (counts[p.categoryId] || 0) + 1;
    });
    return counts;
  }, [normProducts]);

  // 3. Smart Search & Filter with Arabic Normalization
  const filteredProducts = useMemo(() => {
    const normSearch = normalizeArabic(search);

    return normProducts.filter((p) => {
      // If user typed a search query, search across ALL categories automatically
      if (normSearch) {
        const normName = normalizeArabic(p.nameAr);
        const matchName = normName.includes(normSearch);
        const matchPrice = p.price.toString().includes(normSearch);
        
        // Also match category name
        const cat = normCategories.find(c => c.id === p.categoryId);
        const matchCat = cat ? normalizeArabic(cat.nameAr).includes(normSearch) : false;

        return matchName || matchPrice || matchCat;
      }

      // If no search, filter by selected category
      return selectedCategoryId === 0 || p.categoryId === selectedCategoryId;
    });
  }, [normProducts, normCategories, selectedCategoryId, search]);

  const handleProductClick = (product) => {
    if (outOfStockIds.includes(product.id)) return;
    sounds.playTap();
    onSelectProduct(product);
  };

  const handleSelectCategory = (catId) => {
    sounds.playTap();
    setSelectedCategoryId(catId);
    setSearch('');
    setShowCategoryGrid(false);
    window.scrollTo({ top: 0, behavior: 'smooth' });
  };

  const handleClearSearch = () => {
    sounds.playDelete();
    setSearch('');
    if (searchInputRef.current) searchInputRef.current.focus();
  };

  return (
    <div className="max-w-4xl mx-auto p-4 pb-36">
      
      {/* 1. Smart Search Header & Category Quick-Jump */}
      <div 
        className="sticky z-30 bg-[#120A04]/95 backdrop-blur-md pt-1 pb-3 -mx-4 px-4 border-b border-[#361E0D]/40"
        style={{ top: 'var(--header-height, 58px)' }}
      >
        
        <div className="flex items-center gap-2 mb-2.5">
          {/* Search Input Box with Clear Button */}
          <div className="relative flex-1">
            <input
              ref={searchInputRef}
              type="text"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="ابحث عن صنف، مشروب، أرجيلة، وجبة..."
              className="w-full bg-[#1B0F06] border border-[#361E0D] rounded-2xl py-3 pr-10 pl-10 text-sm text-[#F5EBE0] placeholder-[#DDB892]/50 focus:outline-none focus:border-[#D4A373] focus:ring-1 focus:ring-[#D4A373] shadow-inner transition-all"
            />
            <Search className="w-4 h-4 text-[#DDB892] absolute right-3.5 top-3.5" />
            
            {/* Instant Clear Button */}
            {search && (
              <button
                type="button"
                onClick={handleClearSearch}
                className="w-6 h-6 rounded-full bg-[#251408] text-[#DDB892] flex items-center justify-center absolute left-3 top-3 hover:text-white"
              >
                <X className="w-3.5 h-3.5" />
              </button>
            )}
          </div>

          {/* Quick All-Categories Grid Toggle Button */}
          <button
            type="button"
            onClick={() => {
              sounds.playTap();
              setShowCategoryGrid(!showCategoryGrid);
            }}
            className={`h-11 px-3.5 rounded-2xl border flex items-center gap-1.5 text-xs font-bold transition-all touch-active ${
              showCategoryGrid
                ? 'bg-[#D4A373] text-[#120A04] border-[#D4A373] shadow-lg'
                : 'bg-[#1B0F06] text-[#DDB892] border-[#361E0D] hover:border-[#D4A373]/50'
            }`}
            title="تصفح جميع الأقسام"
          >
            <Grid className="w-4 h-4" />
            <span className="hidden sm:inline">الأقسام</span>
          </button>
        </div>

        {/* 2. Horizontal Fast-Scroll Category Pills (when not searching) */}
        {!search && (
          <div className="flex gap-2 overflow-x-auto pb-1 scrollbar-none -mx-4 px-4 scroll-smooth">
            <button
              onClick={() => handleSelectCategory(0)}
              className={`flex items-center gap-1.5 px-3.5 py-2 rounded-2xl text-xs font-bold whitespace-nowrap transition-all touch-active shadow-sm ${
                selectedCategoryId === 0
                  ? 'bg-gradient-to-r from-[#D4A373] to-[#C28C58] text-[#120A04] font-black scale-105 shadow-md shadow-[#D4A373]/20'
                  : 'bg-[#1B0F06] text-[#F5EBE0] border border-[#361E0D] hover:border-[#D4A373]/50'
              }`}
            >
              <Sparkles className="w-3.5 h-3.5" />
              <span>الكل ({normProducts.length})</span>
            </button>

            {normCategories.map((cat) => {
              const isSelected = selectedCategoryId === cat.id;
              const count = categoryCounts[cat.id] || 0;
              return (
                <button
                  key={cat.id}
                  onClick={() => handleSelectCategory(cat.id)}
                  className={`flex items-center gap-1.5 px-3.5 py-2 rounded-2xl text-xs font-bold whitespace-nowrap transition-all touch-active shadow-sm ${
                    isSelected
                      ? 'bg-gradient-to-r from-[#D4A373] to-[#C28C58] text-[#120A04] font-black scale-105 shadow-md shadow-[#D4A373]/20'
                      : 'bg-[#1B0F06] text-[#F5EBE0] border border-[#361E0D] hover:border-[#D4A373]/50'
                  }`}
                >
                  <span className="text-sm leading-none">{cat.icon || '☕'}</span>
                  <span>{cat.nameAr}</span>
                  {count > 0 && (
                    <span className={`text-[10px] px-1.5 py-0.2 rounded-full ${
                      isSelected ? 'bg-[#120A04]/20 text-[#120A04]' : 'bg-[#251408] text-[#DDB892]'
                    }`}>
                      {count}
                    </span>
                  )}
                </button>
              );
            })}
          </div>
        )}

      </div>

      {/* 3. Full-Screen Category Drawer Modal (when Grid button clicked) */}
      {showCategoryGrid && (
        <div className="fixed inset-0 z-50 bg-black/80 backdrop-blur-sm p-4 flex flex-col justify-center max-w-lg mx-auto animate-fade-in">
          <div className="bg-[#1B0F06] border border-[#361E0D] rounded-3xl p-5 shadow-2xl max-h-[85vh] flex flex-col">
            
            <div className="flex items-center justify-between pb-3 mb-3 border-b border-[#361E0D]">
              <div className="flex items-center gap-2">
                <div className="w-8 h-8 rounded-xl bg-[#D4A373] text-[#120A04] flex items-center justify-center font-bold">
                  <Grid className="w-4 h-4" />
                </div>
                <h3 className="text-base font-black text-[#F5EBE0]">اختر القسم للانتقال السريع</h3>
              </div>
              <button
                onClick={() => setShowCategoryGrid(false)}
                className="w-8 h-8 rounded-xl bg-[#251408] text-[#DDB892] flex items-center justify-center hover:text-white"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            <div className="grid grid-cols-2 gap-2.5 overflow-y-auto pr-1 flex-1 py-1">
              <button
                onClick={() => handleSelectCategory(0)}
                className={`p-3 rounded-2xl border text-right transition-all flex items-center justify-between ${
                  selectedCategoryId === 0
                    ? 'bg-[#D4A373] text-[#120A04] font-black border-[#D4A373]'
                    : 'bg-[#251408] text-[#F5EBE0] border-[#42250F] hover:border-[#D4A373]/50'
                }`}
              >
                <div className="flex items-center gap-2">
                  <Sparkles className="w-4 h-4 text-[#D4A373]" />
                  <span className="text-xs font-bold">جميع الأصناف</span>
                </div>
                <span className="text-[11px] opacity-75 font-black">{normProducts.length}</span>
              </button>

              {normCategories.map((cat) => {
                const isSelected = selectedCategoryId === cat.id;
                const count = categoryCounts[cat.id] || 0;
                return (
                  <button
                    key={cat.id}
                    onClick={() => handleSelectCategory(cat.id)}
                    className={`p-3 rounded-2xl border text-right transition-all flex items-center justify-between ${
                      isSelected
                        ? 'bg-[#D4A373] text-[#120A04] font-black border-[#D4A373]'
                        : 'bg-[#251408] text-[#F5EBE0] border-[#42250F] hover:border-[#D4A373]/50'
                    }`}
                  >
                    <div className="flex items-center gap-2 overflow-hidden">
                      <span className="text-base">{cat.icon || '☕'}</span>
                      <span className="text-xs font-bold truncate">{cat.nameAr}</span>
                    </div>
                    <span className="text-[11px] opacity-75 font-black mr-1">{count}</span>
                  </button>
                );
              })}
            </div>

          </div>
        </div>
      )}

      {/* 4. Search Results Badge Header */}
      {search && (
        <div className="flex items-center justify-between mb-3 px-1">
          <span className="text-xs text-[#DDB892] font-bold">
            نتائج البحث عن "<strong className="text-[#F5EBE0]">{search}</strong>" ({filteredProducts.length} صنف)
          </span>
          <button
            onClick={handleClearSearch}
            className="text-xs text-[#E07A5F] hover:underline font-bold"
          >
            إلغاء البحث
          </button>
        </div>
      )}

      {/* 5. Products Grid (2 columns on mobile, 3 tablet, 4 desktop) */}
      <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-3 mt-3">
        {filteredProducts.map((prod) => {
          const isOut = outOfStockIds.includes(prod.id);
          const hasSizes = prod.sizes && prod.sizes.length > 0;
          const hasMods = prod.modifiers && prod.modifiers.length > 0;

          return (
            <button
              key={prod.id}
              disabled={isOut}
              onClick={() => handleProductClick(prod)}
              className={`group relative rounded-3xl p-3 border transition-all text-right touch-active flex flex-col justify-between min-h-[145px] ${
                isOut
                  ? 'bg-[#1B0F06]/50 border-[#361E0D] opacity-40 cursor-not-allowed'
                  : 'bg-[#1B0F06] border-[#361E0D] hover:border-[#D4A373]/60 hover:shadow-lg shadow-md active:scale-95'
              }`}
            >
              {/* Product Header / Image or Icon */}
              <div className="flex items-start justify-between w-full mb-2">
                <div className="w-12 h-12 rounded-2xl bg-[#251408] border border-[#42250F] flex items-center justify-center text-[#D4A373] overflow-hidden shadow-inner group-hover:border-[#D4A373]/40 transition-all">
                  <ProductThumbnail 
                    imagePath={prod.imagePath} 
                    nameAr={prod.nameAr} 
                    categoryName={normCategories.find(c => c.id === prod.categoryId)?.nameAr || ''} 
                  />
                </div>

                {hasSizes && (
                  <span className="text-[10px] font-black px-2 py-0.5 rounded-lg bg-[#251408] border border-[#42250F] text-[#D4A373] shadow-xs">
                    أحجام
                  </span>
                )}
              </div>

              {/* Product Info */}
              <div className="w-full">
                <h4 className="font-bold text-sm text-[#F5EBE0] line-clamp-2 leading-snug mb-1.5 group-hover:text-[#D4A373] transition-colors">
                  {prod.nameAr}
                </h4>

                <div className="flex items-center justify-between mt-1">
                  <span className="text-base font-black text-[#D4A373]">
                    {Number(prod.price).toFixed(2)} ₪
                  </span>
                  
                  <div className="w-7 h-7 rounded-xl bg-gradient-to-br from-[#D4A373] to-[#8C6239] text-[#120A04] flex items-center justify-center shadow-md group-hover:scale-110 transition-all">
                    <Plus className="w-4 h-4 font-black" />
                  </div>
                </div>
              </div>

              {/* Out of stock overlay */}
              {isOut && (
                <div className="absolute inset-0 bg-[#120A04]/85 backdrop-blur-xs rounded-3xl flex items-center justify-center">
                  <span className="text-xs font-black text-[#E07A5F] px-3 py-1 rounded-xl bg-red-950/60 border border-red-900">
                    غير متوفر اليوم
                  </span>
                </div>
              )}
            </button>
          );
        })}
      </div>

      {/* 6. Empty State */}
      {filteredProducts.length === 0 && (
        <div className="text-center py-16 text-[#DDB892]/70 bg-[#1B0F06]/50 rounded-3xl border border-[#361E0D] p-6 mt-4">
          <Coffee className="w-10 h-10 mx-auto text-[#D4A373]/40 mb-3" />
          <p className="text-base font-bold text-[#F5EBE0] mb-1">لم يتم العثور على أي صنف</p>
          <p className="text-xs text-[#DDB892]">جرب البحث بكلمة أخرى أو اختر قسماً من الأقسام بالأعلى</p>
          {search && (
            <button
              onClick={handleClearSearch}
              className="mt-4 px-4 py-2 rounded-xl bg-[#251408] border border-[#42250F] text-[#D4A373] text-xs font-bold hover:bg-[#361E0D]"
            >
              مسح البحث وعرض كل الأصناف
            </button>
          )}
        </div>
      )}

    </div>
  );
}
