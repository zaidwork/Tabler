import test from 'node:test';
import assert from 'node:assert/strict';
import {
  normalizePhone,
  validateRegistrationForm,
  computeProgress,
  formatRewardBadge,
  urlBase64ToUint8Array,
} from './loyaltyHelpers.js';

test('normalizePhone handles Arabic digits and Palestine/Israel country codes', () => {
  assert.equal(normalizePhone('٠٥٩٩ ١٢٣ ٤٥٦'), '0599123456');
  assert.equal(normalizePhone('+970-599-123-456'), '0599123456');
  assert.equal(normalizePhone('+972599123456'), '0599123456');
});

test('validateRegistrationForm requires password confirmation twice and allows optional birthDate', () => {
  const mismatch = validateRegistrationForm({
    fullName: 'زيد بشار',
    phone: '0599123456',
    password: 'secret1',
    confirmPassword: 'secret2',
    birthDate: '',
  });
  assert.equal(mismatch.ok, false);

  const validNoBirth = validateRegistrationForm({
    fullName: 'زيد بشار',
    phone: '٠٥٩٩١٢٣٤٥٦',
    password: 'secret1',
    confirmPassword: 'secret1',
    birthDate: '',
  });
  assert.equal(validNoBirth.ok, true);
  assert.equal(validNoBirth.payload.phone, '0599123456');
  assert.equal(validNoBirth.payload.birthDate, null);

  const validWithBirth = validateRegistrationForm({
    fullName: 'زيد بشار',
    phone: '0599123456',
    password: 'secret1',
    confirmPassword: 'secret1',
    birthDate: '1999-04-15',
  });
  assert.equal(validWithBirth.ok, true);
  assert.equal(validWithBirth.payload.birthDate, '1999-04-15');
});

test('computeProgress respects Admin-configured mode (Points, Stamps, Both)', () => {
  const p = computeProgress({ points: 65, stamps: 4 }, { mode: 'Both', points_target: 100, stamps_target: 7 });
  assert.equal(p.showPoints, true);
  assert.equal(p.showStamps, true);
  assert.equal(p.pointsPercent, 65);
  assert.equal(p.pointsRemaining, 35);
  assert.equal(p.stampsRemaining, 3);

  const stampsOnly = computeProgress({ points: 65, stamps: 7 }, { mode: 'Stamps', points_target: 100, stamps_target: 7 });
  assert.equal(stampsOnly.showPoints, false);
  assert.equal(stampsOnly.showStamps, true);
  assert.equal(stampsOnly.stampsPercent, 100);
});

test('formatRewardBadge and urlBase64ToUint8Array produce expected outputs', () => {
  assert.match(formatRewardBadge({ reward_type: 'PercentDiscount', reward_value: 20 }), /20%/);
  assert.match(formatRewardBadge({ reward_type: 'FreeDrink', reward_value: 15 }), /15/);
  const bytes = urlBase64ToUint8Array('AQID');
  assert.deepEqual(Array.from(bytes), [1, 2, 3]);
});
