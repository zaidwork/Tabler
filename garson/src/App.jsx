import React, { useState, useEffect } from 'react';
import confetti from 'canvas-confetti';
import Header from './components/Header';
import WaiterLogin from './components/WaiterLogin';
import TablesView from './components/TablesView';
import OrderBuilder from './components/OrderBuilder';
import ItemModal from './components/ItemModal';
import CartDrawer from './components/CartDrawer';
import PrintRoutingModal from './components/PrintRoutingModal';
import { getSupabase, DEFAULT_TABLES, DEFAULT_CATEGORIES } from './lib/supabase';
import { sounds } from './lib/audio';

export default function App() {
  // 1. Waiter Auth State
  const [activeWaiter, setActiveWaiter] = useState(() => {
    const saved = localStorage.getItem('omerta_active_waiter');
    return saved ? JSON.parse(saved) : null;
  });

  // 2. Navigation & Selection State
  const [selectedTable, setSelectedTable] = useState(null);
  const [tables, setTables] = useState(DEFAULT_TABLES);
  const [activeOrders, setActiveOrders] = useState([]);
  
  // 3. Menu & Waiters State
  const [categories, setCategories] = useState(DEFAULT_CATEGORIES);
  const [products, setProducts] = useState([]);
  const [outOfStockIds, setOutOfStockIds] = useState([]);
  const [waiters, setWaiters] = useState([]);

  // 4. Cart & Modals State
  const [cartItems, setCartItems] = useState([]);
  const [generalNote, setGeneralNote] = useState('');
  const [selectedProductForModal, setSelectedProductForModal] = useState(null);
  const [isPrintModalOpen, setIsPrintModalOpen] = useState(false);
  const [isConnected, setIsConnected] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);

  // Initialize and Sync Supabase Data
  useEffect(() => {
    const supabase = getSupabase();
    if (!supabase) return;

    let isMounted = true;

    // A. Fetch Initial Data
    const fetchData = async () => {
      try {
        // Fetch Tables
        const { data: tablesData } = await supabase
          .from('omerta_tables')
          .select('*')
          .order('number', { ascending: true });
        
        if (isMounted && tablesData && tablesData.length > 0) {
          setTables(tablesData);
          setIsConnected(true);
        }

        // Fetch Active Orders
        const { data: ordersData } = await supabase
          .from('omerta_orders')
          .select('*')
          .eq('status', 'Active');
        
        if (isMounted && ordersData) {
          setActiveOrders(ordersData);
        }

        // If the selected table was freed or paid on the Cashier, close table view and clear cart
        if (isMounted && tablesData && ordersData) {
          setSelectedTable(prev => {
            if (prev) {
              const freshTable = tablesData.find(t => t.number === prev.number || t.id === prev.id);
              const hasActiveOrder = ordersData.some(o => (o.table_number === prev.number || o.table_id === prev.id) && o.status === 'Active');
              if (freshTable && freshTable.status === 'Available' && !hasActiveOrder && prev.status === 'Occupied') {
                setCartItems([]);
                setGeneralNote('');
                return null;
              }
            }
            return prev;
          });
        }

        // Fetch Menu & Waiters
        const { data: menuData } = await supabase
          .from('omerta_menu')
          .select('*')
          .eq('id', 1)
          .single();
        
        if (isMounted && menuData) {
          if (menuData.categories_json && menuData.categories_json.length > 0) {
            setCategories(menuData.categories_json);
          }
          if (menuData.products_json && menuData.products_json.length > 0) {
            setProducts(menuData.products_json);
          }
          if (menuData.out_of_stock_ids) {
            setOutOfStockIds(menuData.out_of_stock_ids);
          }
          if (menuData.waiters_json) {
            setWaiters(menuData.waiters_json);
          }
        }
      } catch (err) {
        console.warn('Error fetching Supabase data, using offline state:', err);
      }
    };

    fetchData();
    const pollInterval = setInterval(fetchData, 3000);

    // B. Realtime Subscriptions
    try {
      const channel = supabase
        .channel('omerta-realtime-garson')
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_tables' }, (payload) => {
          if (payload.eventType === 'UPDATE' || payload.eventType === 'INSERT') {
            setTables(prev => prev.map(t => t.id === payload.new.id ? { ...t, ...payload.new } : t));
            if (payload.new.status === 'Available') {
              setActiveOrders(prev => prev.filter(o => o.table_id !== payload.new.id && o.table_number !== payload.new.number));
              setSelectedTable(prev => {
                if (prev && (prev.id === payload.new.id || prev.number === payload.new.number)) {
                  setCartItems([]);
                  setGeneralNote('');
                  return null;
                }
                return prev;
              });
            }
          }
        })
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_orders' }, (payload) => {
          if (payload.eventType === 'INSERT' || payload.eventType === 'UPDATE') {
            setActiveOrders(prev => {
              const filtered = prev.filter(o => o.id !== payload.new.id && o.table_number !== payload.new.table_number);
              return payload.new.status === 'Active' ? [...filtered, payload.new] : filtered;
            });
            if (payload.new.status !== 'Active') {
              setTables(prev => prev.map(t => (t.id === payload.new.table_id || t.number === payload.new.table_number) ? { ...t, status: 'Available', current_order_id: null, occupied_since: null } : t));
              setSelectedTable(prev => {
                if (prev && (prev.id === payload.new.table_id || prev.number === payload.new.table_number)) {
                  setCartItems([]);
                  setGeneralNote('');
                  return null;
                }
                return prev;
              });
            }
          }
        })
        .on('postgres_changes', { event: '*', schema: 'public', table: 'omerta_menu' }, (payload) => {
          if (payload.new) {
            if (payload.new.categories_json) setCategories(payload.new.categories_json);
            if (payload.new.products_json) setProducts(payload.new.products_json);
            if (payload.new.out_of_stock_ids) setOutOfStockIds(payload.new.out_of_stock_ids);
            if (payload.new.waiters_json) setWaiters(payload.new.waiters_json);
          }
        })
        .subscribe((status) => {
          if (status === 'SUBSCRIBED') {
            setIsConnected(true);
          }
        });

      return () => {
        isMounted = false;
        clearInterval(pollInterval);
        supabase.removeChannel(channel);
      };
    } catch (e) {
      console.warn('Realtime subscription error:', e);
      return () => {
        isMounted = false;
        clearInterval(pollInterval);
      };
    }
  }, []);

  // 🛡️ Security Watcher: Auto-logout immediately if the waiter's account is deleted or system is reset
  useEffect(() => {
    if (activeWaiter && isConnected) {
      if (!waiters || waiters.length === 0) {
        // All waiters deleted or system reset
        sounds.playDelete();
        setActiveWaiter(null);
        localStorage.removeItem('omerta_active_waiter');
        setSelectedTable(null);
        setCartItems([]);
      } else {
        const stillValid = waiters.some(w => (w.id === activeWaiter.id || w.name === activeWaiter.name) && (w.role === 'Waiter' || w.role === 'جارسون'));
        if (!stillValid) {
          sounds.playDelete();
          setActiveWaiter(null);
          localStorage.removeItem('omerta_active_waiter');
          setSelectedTable(null);
          setCartItems([]);
        }
      }
    }
  }, [waiters, activeWaiter, isConnected]);

  // When a table is selected, load existing order items and notes if table is occupied
  const handleSelectTable = (table) => {
    setSelectedTable(table);
    const existingOrder = activeOrders.find(o => (o.table_id === table.id || o.table_number === table.number) && o.status === 'Active');
    if (existingOrder && existingOrder.items_json) {
      const items = Array.isArray(existingOrder.items_json) ? existingOrder.items_json : [];
      setCartItems(items);
      setGeneralNote(existingOrder.notes || '');
    } else {
      setCartItems([]);
      setGeneralNote('');
    }
  };

  // Waiter Selection
  const handleSelectWaiter = (waiter) => {
    setActiveWaiter(waiter);
    localStorage.setItem('omerta_active_waiter', JSON.stringify(waiter));
  };

  const handleLogout = () => {
    setActiveWaiter(null);
    localStorage.removeItem('omerta_active_waiter');
  };

  // Add Item to Cart
  const handleAddToCart = (item) => {
    setCartItems((prev) => {
      // Look for identical item (same productId, sizeName, modifiers, note)
      const existingIdx = prev.findIndex(
        i => i.productId === item.productId &&
             i.sizeName === item.sizeName &&
             JSON.stringify(i.modifiers || []) === JSON.stringify(item.modifiers || []) &&
             (i.note || '') === (item.note || '')
      );

      if (existingIdx >= 0) {
        const updated = [...prev];
        updated[existingIdx].quantity += item.quantity;
        return updated;
      }
      return [...prev, item];
    });
  };

  // Update Item Quantity
  const handleUpdateQuantity = (index, newQty) => {
    if (newQty <= 0) {
      handleRemoveItem(index);
    } else {
      setCartItems(prev => {
        const updated = [...prev];
        updated[index].quantity = newQty;
        return updated;
      });
    }
  };

  // Remove Item
  const handleRemoveItem = (index) => {
    setCartItems(prev => prev.filter((_, i) => i !== index));
  };

  // 🚀 Send Order to Cashier & Reserve Table
  const handleSendToCashier = async () => {
    if (!selectedTable || cartItems.length === 0) return;
    setIsSubmitting(true);

    try {
      const supabase = getSupabase();
      const total = cartItems.reduce((sum, item) => sum + (item.unitPrice || item.price) * item.quantity, 0);

      if (supabase) {
        // 1. Create or Update Order in Supabase
        const existingOrder = activeOrders.find(o => (o.table_id === selectedTable.id || o.table_number === selectedTable.number) && o.status === 'Active');
        
        let orderId = existingOrder?.id;

        if (existingOrder) {
          const { data: updatedOrder } = await supabase
            .from('omerta_orders')
            .update({
              items_json: cartItems,
              total_amount: total,
              notes: generalNote || '',
              waiter_name: activeWaiter?.name || 'جارسون',
              updated_at: new Date().toISOString()
            })
            .eq('id', existingOrder.id)
            .select()
            .single();
          
          orderId = updatedOrder?.id || existingOrder.id;
        } else {
          const { data: newOrder } = await supabase
            .from('omerta_orders')
            .insert({
              table_id: selectedTable.id,
              table_number: selectedTable.number,
              waiter_name: activeWaiter?.name || 'جارسون',
              items_json: cartItems,
              total_amount: total,
              notes: generalNote || '',
              status: 'Active'
            })
            .select()
            .single();

          orderId = newOrder?.id;
        }

        // 2. Update Table Status to Occupied
        await supabase
          .from('omerta_tables')
          .update({
            status: 'Occupied',
            current_order_id: orderId,
            occupied_since: selectedTable.occupied_since || new Date().toISOString(),
            updated_at: new Date().toISOString()
          })
          .eq('number', selectedTable.number);

        // 3. Send Realtime Notification to Cashier
        await supabase
          .from('omerta_notifications')
          .insert({
            type: 'new_order',
            table_number: selectedTable.number,
            waiter_name: activeWaiter?.name || 'جارسون',
            message: `طلب جديد لطاولة ${selectedTable.number} بمبلغ ${total.toFixed(2)} ₪ من ${activeWaiter?.name || 'جارسون'}`
          });

        // 4. Record Audit Log for Admin Oversight
        await supabase
          .from('omerta_audit_logs')
          .insert({
            user_name: activeWaiter?.name || 'جارسون',
            action: 'إرسال طلب طاولة',
            table_number: selectedTable.number,
            details: `تم إرسال ${cartItems.length} أصناف بإجمالي ${total.toFixed(2)} ₪`
          });
      }

      // Celebratory Confetti & Sound
      sounds.playSuccess();
      confetti({
        particleCount: 80,
        spread: 60,
        origin: { y: 0.8 },
        colors: ['#D4A373', '#2E7D32', '#F5EBE0']
      });

      // Update local state and return to tables
      setTables(prev => prev.map(t => (t.id === selectedTable.id || t.number === selectedTable.number) ? { ...t, status: 'Occupied', occupied_since: t.occupied_since || new Date().toISOString() } : t));
      setSelectedTable(null);
      setCartItems([]);
      setGeneralNote('');
    } catch (err) {
      console.error('Error sending order to cashier:', err);
      alert('تم حفظ الطلب محلياً. يرجى التحقق من اتصال الإنترنت.');
    } finally {
      setIsSubmitting(false);
    }
  };

  // 🗑️ Cancel / Delete Entire Table Order & Free Table
  const handleCancelOrder = async () => {
    if (!selectedTable) return;

    setIsSubmitting(true);
    try {
      const supabase = getSupabase();
      if (supabase) {
        // 1. Mark active order for this table as Cancelled
        await supabase
          .from('omerta_orders')
          .update({
            status: 'Cancelled',
            updated_at: new Date().toISOString()
          })
          .eq('table_number', selectedTable.number)
          .eq('status', 'Active');

        // 2. Free the table in Supabase
        await supabase
          .from('omerta_tables')
          .update({
            status: 'Available',
            current_order_id: null,
            occupied_since: null,
            updated_at: new Date().toISOString()
          })
          .eq('number', selectedTable.number);

        // 3. Log Audit
        await supabase
          .from('omerta_audit_logs')
          .insert({
            user_name: activeWaiter?.name || 'جارسون',
            action: 'إلغاء وحذف طلب طاولة',
            table_number: selectedTable.number,
            details: 'تم إلغاء الطلب وتفريغ الطاولة من الجارسون'
          });
      }

      // Update local state
      setTables(prev => prev.map(t => (t.id === selectedTable.id || t.number === selectedTable.number) ? { ...t, status: 'Available', current_order_id: null, occupied_since: null } : t));
      setActiveOrders(prev => prev.filter(o => o.table_number !== selectedTable.number && o.table_id !== selectedTable.id));
      setSelectedTable(null);
      setCartItems([]);
      setGeneralNote('');
    } catch (err) {
      console.error('Error cancelling order:', err);
    } finally {
      setIsSubmitting(false);
    }
  };

  // 🖨️ Dispatch Print Routing
  const handleDispatchPrint = async (targetPrinter, printItems) => {
    if (!selectedTable || printItems.length === 0) return;

    try {
      const supabase = getSupabase();
      if (supabase) {
        await supabase
          .from('omerta_print_jobs')
          .insert({
            target_printer: targetPrinter,
            table_number: selectedTable.number,
            waiter_name: activeWaiter?.name || 'جارسون',
            items_json: printItems,
            notes: generalNote || '',
            status: 'Pending'
          });
      }

      sounds.playSuccess();
      setIsPrintModalOpen(false);
      
      confetti({
        particleCount: 40,
        spread: 50,
        origin: { y: 0.85 }
      });
    } catch (err) {
      console.error('Error dispatching print job:', err);
    }
  };

  // If waiter is not logged in, show login selector
  if (!activeWaiter) {
    return (
      <div className="min-h-screen bg-[#120A04] text-[#F5EBE0]">
        <WaiterLogin onSelectWaiter={handleSelectWaiter} waiters={waiters} />
      </div>
    );
  }

  return (
    <div className="min-h-screen bg-[#120A04] text-[#F5EBE0] flex flex-col selection:bg-[#D4A373] selection:text-[#120A04]">
      
      {/* Top App Header */}
      <Header
        activeWaiter={activeWaiter}
        onLogout={handleLogout}
        selectedTable={selectedTable}
        onBackToTables={() => {
          setSelectedTable(null);
          setCartItems([]);
          setGeneralNote('');
        }}
        isConnected={isConnected}
        activeOrderItemsCount={cartItems.reduce((sum, item) => sum + item.quantity, 0)}
      />

      {/* Main View Area: Tables Grid OR Order Builder */}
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

      {/* Cart Drawer for Active Table */}
      {selectedTable && (
        <CartDrawer
          table={selectedTable}
          items={cartItems}
          generalNote={generalNote}
          onUpdateGeneralNote={setGeneralNote}
          onUpdateQuantity={handleUpdateQuantity}
          onRemoveItem={handleRemoveItem}
          onSendToCashier={handleSendToCashier}
          onOpenPrintModal={() => setIsPrintModalOpen(true)}
          onCancelOrder={handleCancelOrder}
          isSubmitting={isSubmitting}
        />
      )}

      {/* Item Customizer Modal (Sizes, Modifiers, Notes) */}
      {selectedProductForModal && (
        <ItemModal
          product={selectedProductForModal}
          onClose={() => setSelectedProductForModal(null)}
          onAddToCart={handleAddToCart}
        />
      )}

      {/* Print Dispatcher Modal */}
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
