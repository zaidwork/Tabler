import test from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import {
  addItemToCart,
  updateCartItemQuantity,
  removeCartItem,
  calculateCartTotals,
  buildOrderItem,
  formatItemDisplayName,
  resolveProductImageUrl,
  computePinHashHex,
  matchWaiterLocally
} from './orderHelpers.js';

test('addItemToCart is immutable and does not mutate existing item objects (StrictMode safe)', () => {
  const original = [{ productId: 10, nameAr: 'موهيتو', sizeName: 'XL', unitPrice: 12, price: 12, quantity: 1, modifiers: [], note: '' }];
  const snapshotBefore = JSON.parse(JSON.stringify(original));

  const next = addItemToCart(original, { productId: 10, nameAr: 'موهيتو', sizeName: 'XL', unitPrice: 12, price: 12, quantity: 1, modifiers: [], note: '' });
  // Simulate React StrictMode invoking state updater twice on same prev array
  const nextTwice = addItemToCart(original, { productId: 10, nameAr: 'موهيتو', sizeName: 'XL', unitPrice: 12, price: 12, quantity: 1, modifiers: [], note: '' });

  assert.deepEqual(original, snapshotBefore, 'Original array and item object must never be mutated');
  assert.equal(next[0].quantity, 2);
  assert.equal(nextTwice[0].quantity, 2, 'Running updater twice on same prev state must yield 2, not 3');
});

test('updateCartItemQuantity is immutable and removes item when qty <= 0', () => {
  const original = [
    { productId: 1, nameAr: 'قهوة', unitPrice: 10, quantity: 2 },
    { productId: 0, nameAr: 'خصم دفعة جزئية سابقة', unitPrice: -20, quantity: 1 }
  ];
  const updated = updateCartItemQuantity(original, 0, 3);
  assert.equal(original[0].quantity, 2, 'Original item must not be mutated');
  assert.equal(updated[0].quantity, 3);

  const removed = updateCartItemQuantity(original, 0, 0);
  assert.equal(removed.length, 1);

  // Virtual partial payment line (productId <= 0) must be protected from removal/edits
  const protectedEdit = updateCartItemQuantity(original, 1, 0);
  assert.equal(protectedEdit.length, 2);
  assert.equal(removeCartItem(original, 1).length, 2);
});

test('calculateCartTotals preserves discount and handles zero-price complimentary items', () => {
  const items = [
    { productId: 1, nameAr: 'لاتيه', unitPrice: 15, price: 15, quantity: 2 },
    { productId: 2, nameAr: 'مياه مجانية', unitPrice: 0, price: 5, quantity: 1 }
  ];
  const res = calculateCartTotals(items, 5);
  assert.equal(res.subtotal, 30, 'unitPrice=0 must not fall back to price=5');
  assert.equal(res.discount, 5);
  assert.equal(res.total, 25);
  assert.equal(res.itemCount, 3);

  // Over-discount clamps cleanly to subtotal
  const clamped = calculateCartTotals(items, 50);
  assert.equal(clamped.discount, 30);
  assert.equal(clamped.total, 0);
});

test('buildOrderItem keeps nameAr pure without duplicating sizeName', () => {
  const prod = { id: 55, nameAr: 'موهيتو فراولة', price: 10 };
  const item = buildOrderItem(prod, { name: 'XL', price: 12 }, ['ثلج إضافي'], 2, '  بارد  ');
  assert.equal(item.nameAr, 'موهيتو فراولة');
  assert.equal(item.sizeName, 'XL');
  assert.equal(item.unitPrice, 12);
  assert.equal(item.price, 12);
  assert.equal(item.note, 'بارد');
  assert.equal(formatItemDisplayName(item), 'موهيتو فراولة (XL)');
  // Legacy item that already embedded size in nameAr must not double-print it
  assert.equal(formatItemDisplayName({ nameAr: 'موهيتو فراولة (XL)', sizeName: 'XL' }), 'موهيتو فراولة (XL)');
});

test('resolveProductImageUrl resolves local filenames to /images/ and blocks traversal', () => {
  assert.equal(resolveProductImageUrl('product_1.jpg'), '/images/product_1.jpg');
  assert.equal(resolveProductImageUrl('Images\\product_42.png'), '/images/product_42.png');
  assert.equal(resolveProductImageUrl('https://cdn.example.com/a.jpg'), 'https://cdn.example.com/a.jpg');
  assert.equal(resolveProductImageUrl('../secrets.env'), null);
  assert.equal(resolveProductImageUrl(''), null);
});

test('computePinHashHex matches Node SHA-256 (same algorithm as C# SupabaseSyncService)', () => {
  const expected = crypto.createHash('sha256').update('roma_pin_v1:1234', 'utf8').digest('hex');
  assert.equal(computePinHashHex('1234'), expected);
  assert.equal(computePinHashHex('١٢٣٤'), expected, 'Arabic-Indic digits must normalize identically');

  const waiters = [
    { id: 1, name: 'حسين', pinHash: expected, role: 'Admin' },
    { id: 2, name: 'مجد', pin: '5555', role: 'Waiter' }
  ];
  assert.equal(matchWaiterLocally(waiters, '1234')?.id, 1);
  assert.equal(matchWaiterLocally(waiters, '5555')?.id, 2);
  assert.equal(matchWaiterLocally(waiters, '9999'), null);
});
