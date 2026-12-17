import React, { useState, useEffect, useRef } from 'react';
import confetti from 'canvas-confetti';
import Header from './components/Header';
import WaiterLogin from './components/WaiterLogin';
import TablesView from './components/TablesView';
import OrderBuilder from './components/OrderBuilder';
import ItemModal from './components/ItemModal';
import CartDrawer from './components/CartDrawer';
import PrintRoutingModal from './components/PrintRoutingModal';
import { getSupabase, DEFAULT_TABLES, DEFAULT_CATEGORIES, DEFAULT_WAITERS } from './lib/supabase';
import { sounds } from './lib/audio';
import {
  addItemToCart,
  updateCartItemQuantity,
  removeCartItem,
  calculateCartTotals
} from './lib/orderHelpers';

function loadSavedWaiter() {
  try {
    const saved = localStorage.getItem('omerta_active_waiter');
    if (!saved) return null;
    const parsed = JSON.parse(saved);
    return parsed && typeof parsed === 'object' && parsed.name ? parsed : null;
  } catch {
    try { localStorage.removeItem('omerta_active_waiter'); } catch {}
    return null;
  }
}

export default function App() {
  // 1. Waiter Auth State
  const [activeWaiter, setActiveWaiter] = useState(loadSavedWaiter);

  // 2. Navigation & Selection State
  const [selectedTable, setSelectedTable] = useState(null);
  const selectedTableRef = useRef(null);
  useEffect(() => {
    selectedTableRef.current = selectedTable;
  }, [selectedTable]);

  const [tables, setTables] = useState(DEFAULT_TABLES);
  const [activeOrders, setActiveOrders] = useState([]);

  // 3. Menu & Waiters State
  const [categories, setCategories] = useState(DEFAULT_CATEGORIES);
  const [products, setProducts] = useState([]);
  const [outOfStockIds, setOutOfStockIds] = useState([]);
  const [waiters, setWaiters] = useState(DEFAULT_WAITERS);

  // 4. Cart, Discount, Toast & Modals State
  const [cartItems, setCartItems] = useState([]);
  const [activeDiscount, setActiveDiscount] = useState(0);
  const [generalNote, setGeneralNote] = useState('');
  const [selectedProductForModal, setSelectedProductForModal] = useState(null);
  const [isPrintModalOpen, setIsPrintModalOpen] = useState(false);
  const [isConnected, setIsConnected] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [errorBanner, setErrorBanner] = useState('');

  const showErrorBanner = (msg) => {
    setErrorBanner(msg);
    setTimeout(() => {
      setErrorBanner((cur) => (cur === msg ? '' : cur));
    }, 5000);
  };

  const clearTableSelection = () => {
    setSelectedTable(null);
    setCartItems([]);
    setActiveDiscount(0);
    setGeneralNote('');
  };

  // Initialize and Sync Supabase Data (Hardened v3.0)
  useEffect(() => {
    const supabase = getSupabase();
    if (!supabase) return;

    let isMounted = true;
    let lastTablesJson = '';
    let lastOrdersJson = '';

    const fetchMenu = async () => {
      try {
        const { data: menuData, error } = await supabase
          .from('omerta_menu')
          .select('*')
          .eq('id', 1)
          .single();

        if (error) throw error;

        if (isMounted && menuData) {
          if (Array.isArray(menuData.categories_json) && menuData.categories_json.length > 0) {
            setCategories(menuData.categories_json);
          }
          if (Array.isArray(menuData.products_json) && menuData.products_json.length > 0) {
            setProducts(menuData.products_json);
          }
          if (Array.isArray(menuData.out_of_stock_ids)) {
            setOutOfStockIds(menuData.out_of_stock_ids);
          }
          if (Array.isArray(menuData.waiters_json)) {
            setWaiters(menuData.waiters_json);
          }
        }
      } catch (err) {
        console.warn('Error fetching menu:', err);
      }
    };

    const fetchDynamicData = async () => {
      try {
        const { data: tablesData, error: tablesErr } = await supabase
          .from('omerta_tables')
          .select('*')
          .order('number', { ascending: true });

        if (tablesErr) throw tablesErr;

        const { data: ordersData, error: ordersErr } = await supabase
          .from('omerta_orders')
          .select('*')
          .eq('status', 'Active')
          .gt('table_number', 0)
          .limit(200);

        if (ordersErr) throw ordersErr;

        if (!isMounted) return;

        setIsConnected(true);

        if (tablesData && tablesData.length > 0) {
          const freshTablesJson = JSON.stringify(tablesData);
          if (freshTablesJson !== lastTablesJson) {
            lastTablesJson = freshTablesJson;
            setTables(tablesData);
          }
        }

        if (ordersData) {
          const freshOrdersJson = JSON.stringify(ordersData);
          if (freshOrdersJson !== lastOrdersJson) {
            lastOrdersJson = freshOrdersJson;
            setActiveOrders(ordersData);
          }
        }

        // Check if currently viewed occupied table was paid/freed by Cashier (outside state updater!)
        const curTable = selectedTableRef.current;
        if (curTable && tablesData && ordersData) {
          const freshTable = tablesData.find((t) => t.number === curTable.number);
          const hasActiveOrder = ordersData.some(
            (o) => o.table_number === curTable.number && o.status === 'Active'
          );
          if (freshTable && freshTable.status === 'Available' && !hasActiveOrder && curTable.status === 'Occupied') {
            clearTableSelection();
          }
        }
      } catch (err) {
        console.warn('Error fetching tables/orders:', err);
        if (isMounted) setIsConnected(false);
      }
    };

    fetchMenu();
    fetchDynamicData();

    const pollInterval = setInterval(fetchDynamicData, 8000);
    const menuRefreshInterval = setInterval(fetchMenu, 60000);

    const handleOffline = () => {
      if (isMounted) setIsConnected(false);
    };
    const handleOnline = () => {
      if (isMounted) {
        fetchMenu();
        fetchDynamicData();
      }
    };
    window.addEventListener('offline', handleOffline);
    window.addEventListener('online', handleOnline);

    // Realtime Subscriptions
    let channel = null;
    try {
      channel = supabase
        .channel('omerta-realtime-garson')
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_tables' }, (payload) => {
          if (!isMounted) return;
          if (payload.eventType === 'DELETE' && payload.old) {
            setTables((prev) => prev.filter((t) => t.id !== payload.old.id && t.number !== payload.old.number));
            return;
          }
          if ((payload.eventType === 'UPDATE' || payload.eventType === 'INSERT') && payload.new) {
            setTables((prev) => {
              const exists = prev.some((t) => t.number === payload.new.number || t.id === payload.new.id);
              if (exists) {
                return prev.map((t) =>
                  t.number === payload.new.number || t.id === payload.new.id ? { ...t, ...payload.new } : t
                );
              }
              return [...prev, payload.new].sort((a, b) => a.number - b.number);
            });

            if (payload.new.status === 'Available') {
              setActiveOrders((prev) => prev.filter((o) => o.table_number !== payload.new.number));
              const cur = selectedTableRef.current;
              if (cur && cur.number === payload.new.number && cur.status === 'Occupied') {
                clearTableSelection();
              }
            }
          }
        })
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_orders' }, (payload) => {
          if (!isMounted || !payload.new) return;
          if (payload.eventType === 'INSERT' || payload.eventType === 'UPDATE') {
            if (payload.new.table_number <= 0) return;

            setActiveOrders((prev) => {
              const filtered = prev.filter(
                (o) => o.id !== payload.new.id && o.table_number !== payload.new.table_number
              );
              return payload.new.status === 'Active' ? [...filtered, payload.new] : filtered;
            });

            if (payload.new.status !== 'Active') {
              setTables((prev) =>
                prev.map((t) =>
                  t.number === payload.new.table_number
                    ? { ...t, status: 'Available', current_order_id: null, occupied_since: null }
                    : t
                )
              );
              const cur = selectedTableRef.current;
              if (cur && cur.number === payload.new.table_number) {
                clearTableSelection();
              }
            }
          }
        })
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_menu' }, (payload) => {
          if (!isMounted || !payload.new) return;
          if (Array.isArray(payload.new.categories_json)) setCategories(payload.new.categories_json);
          if (Array.isArray(payload.new.products_json)) setProducts(payload.new.products_json);
          if (Array.isArray(payload.new.out_of_stock_ids)) setOutOfStockIds(payload.new.out_of_stock_ids);
          if (Array.isArray(payload.new.waiters_json)) setWaiters(payload.new.waiters_json);
        })
        .subscribe((status) => {
          if (!isMounted) return;
          if (status === 'SUBSCRIBED') {
            setIsConnected(true);
          } else if (status === 'CHANNEL_ERROR' || status === 'TIMED_OUT' || status === 'CLOSED') {
            setIsConnected(false);
          }
        });
    } catch (e) {
      console.warn('Realtime subscription error:', e);
    }

    return () => {
      isMounted = false;
      clearInterval(pollInterval);
      clearInterval(menuRefreshInterval);
      window.removeEventListener('offline', handleOffline);
      window.removeEventListener('online', handleOnline);
      if (channel) {
        supabase.removeChannel(channel);
      }
    };
  }, []);

  // 🛡️ Security Watcher: Auto-logout immediately if the waiter's account is removed in Admin
  useEffect(() => {
    if (activeWaiter && isConnected && Array.isArray(waiters) && waiters.length > 0) {
      const stillValid = waiters.some((w) => w.id === activeWaiter.id || w.name === activeWaiter.name);
      if (!stillValid) {
        sounds.playDelete();
        setActiveWaiter(null);
        try { localStorage.removeItem('omerta_active_waiter'); } catch {}
        clearTableSelection();
      }
    }
  }, [waiters, activeWaiter, isConnected]);

  // Select Table: strictly match by table_number and preserve any cashier discount
  const handleSelectTable = (table) => {
    setSelectedTable(table);
    const existingOrder = activeOrders.find(
      (o) => o.table_number === table.number && o.status === 'Active'
    );
    if (existingOrder && existingOrder.items_json) {
      const items = Array.isArray(existingOrder.items_json) ? existingOrder.items_json : [];
      setCartItems(items);
      setActiveDiscount(Number(existingOrder.discount) || 0);
      setGeneralNote(existingOrder.notes || '');
    } else {
      setCartItems([]);
      setActiveDiscount(0);
      setGeneralNote('');
    }
  };

  // Waiter Selection (strip sensitive pin/pinHash before persisting to localStorage)
  const handleSelectWaiter = (waiter) => {
    const safeProfile = { id: waiter.id, name: waiter.name, role: waiter.role || 'Waiter' };
    setActiveWaiter(safeProfile);
    try { localStorage.setItem('omerta_active_waiter', JSON.stringify(safeProfile)); } catch {}
  };

  const handleLogout = () => {
    setActiveWaiter(null);
    try { localStorage.removeItem('omerta_active_waiter'); } catch {}
    clearTableSelection();
  };

  // Immutable Cart Operations (StrictMode safe)
  const handleAddToCart = (item) => {
    setCartItems((prev) => addItemToCart(prev, item));
  };

  const handleUpdateQuantity = (index, newQty) => {
    setCartItems((prev) => updateCartItemQuantity(prev, index, newQty));
  };

  const handleRemoveItem = (index) => {
    setCartItems((prev) => removeCartItem(prev, index));
  };

  // 🚀 Send Order to Cashier & Reserve Table (strict error checking — zero silent order loss!)
  const handleSendToCashier = async () => {
    if (!selectedTable || cartItems.length === 0 || isSubmitting) return;
    setIsSubmitting(true);
    setErrorBanner('');

    try {
      const supabase = getSupabase();
      if (!supabase) {
        throw new Error('تعذر الاتصال بالخادم السحابي.');
      }

      const { total, discount } = calculateCartTotals(cartItems, activeDiscount);
      const nowIso = new Date().toISOString();
      const waiterName = activeWaiter?.name || 'جارسون';

      // 1. Check live active order for this table_number to avoid duplicate active rows
      const existingLocal = activeOrders.find(
        (o) => o.table_number === selectedTable.number && o.status === 'Active'
      );

      let orderId = existingLocal?.id;

      if (existingLocal) {
        const { data: updatedOrder, error: updErr } = await supabase
          .from('omerta_orders')
          .update({
            items_json: cartItems,
            total_amount: total,
            discount,
            notes: generalNote || '',
            waiter_name: waiterName,
            updated_at: nowIso
          })
          .eq('id', existingLocal.id)
          .select()
          .single();

        if (updErr) throw updErr;
        orderId = updatedOrder?.id || existingLocal.id;
      } else {
        const { data: newOrder, error: insErr } = await supabase
          .from('omerta_orders')
          .insert({
            table_id: selectedTable.number,
            table_number: selectedTable.number,
            waiter_name: waiterName,
            items_json: cartItems,
            total_amount: total,
            discount,
            notes: generalNote || '',
            status: 'Active'
          })
          .select()
          .single();

        if (insErr) throw insErr;
        orderId = newOrder?.id;
      }

      // 2. Update Table Status to Occupied (preserve existing occupied_since)
      const { error: tblErr } = await supabase
        .from('omerta_tables')
        .update({
          status: 'Occupied',
          current_order_id: orderId,
          occupied_since: selectedTable.occupied_since || nowIso,
          updated_at: nowIso
        })
        .eq('number', selectedTable.number);

      if (tblErr) throw tblErr;

      // 3. Best-effort Notification & Audit Log (order is already safely persisted)
      await supabase
        .from('omerta_notifications')
        .insert({
          type: existingLocal ? 'order_updated' : 'new_order',
          table_number: selectedTable.number,
          waiter_name: waiterName,
          message: `طلب طاولة ${selectedTable.number} بمبلغ ${total.toFixed(2)} ₪ من ${waiterName}`
        });

      await supabase
        .from('omerta_audit_logs')
        .insert({
          user_name: waiterName,
          action: 'إرسال طلب طاولة',
          table_number: selectedTable.number,
          details: `تم إرسال ${cartItems.length} أصناف بإجمالي ${total.toFixed(2)} ₪`
        });

      // Celebratory Confetti & Sound ONLY after Supabase confirms persistence!
      setIsConnected(true);
      sounds.playSuccess();
      confetti({
        particleCount: 70,
        spread: 60,
        origin: { y: 0.8 },
        colors: ['#D4A373', '#2E7D32', '#F5EBE0']
      });

      setTables((prev) =>
        prev.map((t) =>
          t.number === selectedTable.number
            ? { ...t, status: 'Occupied', current_order_id: orderId, occupied_since: t.occupied_since || nowIso }
            : t
        )
      );
      clearTableSelection();
    } catch (err) {
      console.error('Error sending order to cashier:', err);
      setIsConnected(false);
      sounds.playDelete();
      showErrorBanner('⚠️ تعذر إرسال الطلب للكاشير! تحقق من اتصال الإنترنت وأعد المحاولة — أصنافك ما زالت محفوظة في السلة.');
    } finally {
      setIsSubmitting(false);
    }
  };

  // 🗑️ Cancel / Delete Entire Table Order & Free Table
  const handleCancelOrder = async () => {
    if (!selectedTable || isSubmitting) return;
    setIsSubmitting(true);
    setErrorBanner('');

    try {
      const supabase = getSupabase();
      if (!supabase) throw new Error('لا يوجد اتصال بالخادم.');

      const nowIso = new Date().toISOString();

      const { error: ordErr } = await supabase
        .from('omerta_orders')
        .update({ status: 'Cancelled', updated_at: nowIso })
        .eq('table_number', selectedTable.number)
        .eq('status', 'Active');

      if (ordErr) throw ordErr;

      const { error: tblErr } = await supabase
        .from('omerta_tables')
        .update({
          status: 'Available',
          current_order_id: null,
          occupied_since: null,
          updated_at: nowIso
        })
        .eq('number', selectedTable.number);

      if (tblErr) throw tblErr;

      await supabase
        .from('omerta_audit_logs')
        .insert({
          user_name: activeWaiter?.name || 'جارسون',
          action: 'إلغاء وحذف طلب طاولة',
          table_number: selectedTable.number,
          details: 'تم إلغاء الطلب وتفريغ الطاولة من الجارسون'
        });

      setTables((prev) =>
        prev.map((t) =>
          t.number === selectedTable.number
            ? { ...t, status: 'Available', current_order_id: null, occupied_since: null }
            : t
        )
      );
      setActiveOrders((prev) => prev.filter((o) => o.table_number !== selectedTable.number));
      clearTableSelection();
    } catch (err) {
      console.error('Error cancelling order:', err);
      setIsConnected(false);
      sounds.playDelete();
      showErrorBanner('⚠️ فشل إلغاء الطلب في السحابة. يرجى التحقق من اتصال الإنترنت والمحاولة مجدداً.');
    } finally {
      setIsSubmitting(false);
    }
  };

  // 🖨️ Dispatch Print Routing (strict error check — returns boolean)
  const handleDispatchPrint = async (targetPrinter, printItems) => {
    if (!selectedTable || printItems.length === 0) return false;

    try {
      const supabase = getSupabase();
      if (!supabase) throw new Error('لا يوجد اتصال بالخادم.');

      const { error } = await supabase
        .from('omerta_print_jobs')
        .insert({
          target_printer: targetPrinter,
          table_number: selectedTable.number,
          waiter_name: activeWaiter?.name || 'جارسون',
          items_json: printItems,
          notes: generalNote || '',
          status: 'Pending'
        });

      if (error) throw error;

      sounds.playSuccess();
      setIsPrintModalOpen(false);
      confetti({ particleCount: 40, spread: 50, origin: { y: 0.85 } });
      return true;
    } catch (err) {
      console.error('Error dispatching print job:', err);
      setIsConnected(false);
      sounds.playDelete();
      showErrorBanner('⚠️ تعذر إرسال أمر الطباعة. تحقق من اتصال الإنترنت وأعد المحاولة.');
      return false;
    }
  };

  if (!activeWaiter) {
    return (
      <div className="min-h-screen bg-[#120A04] text-[#F5EBE0]">
        <WaiterLogin onSelectWaiter={handleSelectWaiter} waiters={waiters} />
      </div>
    );
  }

  const cartSummary = calculateCartTotals(cartItems, activeDiscount);
  const canCancelCurrentTable = Boolean(
    selectedTable && (selectedTable.status === 'Occupied' || cartItems.length > 0)
  );

  return (
    <div className="min-h-screen bg-[#120A04] text-[#F5EBE0] flex flex-col selection:bg-[#D4A373] selection:text-[#120A04]">
      <Header
        activeWaiter={activeWaiter}
        onLogout={handleLogout}
        selectedTable={selectedTable}
        onBackToTables={clearTableSelection}
        isConnected={isConnected}
        activeOrderItemsCount={cartSummary.itemCount}
      />

      {errorBanner && (
        <div className="sticky top-[62px] z-50 max-w-4xl w-full mx-auto px-4 pt-2">
          <div className="bg-red-950/95 border border-red-500/60 text-red-100 text-xs font-bold px-4 py-3 rounded-2xl shadow-xl flex items-center justify-between gap-2">
            <span>{errorBanner}</span>
            <button
              type="button"
              onClick={() => setErrorBanner('')}
              className="px-2 py-0.5 rounded-lg bg-red-900/60 text-white text-[11px]"
            >
              إغلاق
            </button>
          </div>
        </div>
      )}

      <main className="flex-1">
        {!selectedTable ? (
          <TablesView
            tables={tables}
            activeOrders={activeOrders}
            onSelectTable={handleSelectTable}
          />
        ) : (
          <OrderBuilder
            categories={categories}
            products={products}
            outOfStockIds={outOfStockIds}
            onSelectProduct={(product) => setSelectedProductForModal(product)}
          />
        )}
      </main>

      {selectedTable && (
        <CartDrawer
          table={selectedTable}
          items={cartItems}
          discount={activeDiscount}
          generalNote={generalNote}
          onUpdateGeneralNote={setGeneralNote}
          onUpdateQuantity={handleUpdateQuantity}
          onRemoveItem={handleRemoveItem}
          onSendToCashier={handleSendToCashier}
          onOpenPrintModal={() => setIsPrintModalOpen(true)}
          onCancelOrder={canCancelCurrentTable ? handleCancelOrder : null}
          isSubmitting={isSubmitting}
        />
      )}

      {selectedProductForModal && (
        <ItemModal
          product={selectedProductForModal}
          onClose={() => setSelectedProductForModal(null)}
          onAddToCart={handleAddToCart}
        />
      )}

      {isPrintModalOpen && (
        <PrintRoutingModal
          table={selectedTable}
          items={cartItems}
          onClose={() => setIsPrintModalOpen(false)}
          onDispatchPrint={handleDispatchPrint}
        />
      )}
    </div>
  );
}
