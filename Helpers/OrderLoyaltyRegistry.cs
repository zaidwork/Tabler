using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DoubleShoter.Models;

namespace DoubleShoter.Helpers
{
    /// <summary>
    /// Thread-safe application-wide registry of ROMA Club customer cards attached to open POS orders.
    /// - Survives navigation between POSView, LoyaltyView, AdminView, and ReportsView.
    /// - Supports attaching MULTIPLE customer cards to the same table/order cleanly.
    /// - Tracks the cashier's manual discount baseline separately from dynamic VIP auto-discounts &amp; rewards.
    /// </summary>
    public static class OrderLoyaltyRegistry
    {
        public sealed class OrderLoyaltyState
        {
            public double ManualDiscountBaseline { get; set; }
            public List<OrderLoyaltyAttachment> Attachments { get; } = new();
        }

        private static readonly ConcurrentDictionary<int, OrderLoyaltyState> _states = new();
        private static readonly object _syncLock = new();

        public static void Attach(int orderId, LoyaltyCustomer customer, CustomerReward? reward, double manualDiscountBaseline)
        {
            if (orderId <= 0 || customer == null) return;

            lock (_syncLock)
            {
                var state = _states.GetOrAdd(orderId, _ => new OrderLoyaltyState
                {
                    ManualDiscountBaseline = Math.Max(0, Math.Round(manualDiscountBaseline, 2))
                });

                var existing = state.Attachments.FirstOrDefault(a => a.Customer.Id == customer.Id);
                if (existing != null)
                {
                    existing.Customer = customer;
                    existing.SelectedReward = reward;
                }
                else
                {
                    state.Attachments.Add(new OrderLoyaltyAttachment
                    {
                        Customer = customer,
                        SelectedReward = reward,
                        ScannedAt = DateTimeOffset.UtcNow
                    });
                }
            }
        }

        public static bool DetachCustomer(int orderId, long customerId)
        {
            if (orderId <= 0) return false;

            lock (_syncLock)
            {
                if (!_states.TryGetValue(orderId, out var state)) return false;
                int removed = state.Attachments.RemoveAll(a => a.Customer.Id == customerId);
                if (state.Attachments.Count == 0)
                {
                    _states.TryRemove(orderId, out _);
                }
                return removed > 0;
            }
        }

        public static List<OrderLoyaltyAttachment> DetachAll(int orderId)
        {
            if (orderId <= 0) return new List<OrderLoyaltyAttachment>();

            lock (_syncLock)
            {
                if (_states.TryRemove(orderId, out var state))
                {
                    return state.Attachments.ToList();
                }
                return new List<OrderLoyaltyAttachment>();
            }
        }

        public static List<OrderLoyaltyAttachment> GetAttachments(int orderId)
        {
            if (orderId <= 0) return new List<OrderLoyaltyAttachment>();

            lock (_syncLock)
            {
                return _states.TryGetValue(orderId, out var state)
                    ? state.Attachments.ToList()
                    : new List<OrderLoyaltyAttachment>();
            }
        }

        public static bool HasAttachments(int orderId)
        {
            if (orderId <= 0) return false;

            lock (_syncLock)
            {
                return _states.TryGetValue(orderId, out var state) && state.Attachments.Count > 0;
            }
        }

        public static double GetManualDiscountBaseline(int orderId)
        {
            if (orderId <= 0) return 0;

            lock (_syncLock)
            {
                return _states.TryGetValue(orderId, out var state) ? state.ManualDiscountBaseline : 0;
            }
        }

        public static void SetManualDiscountBaseline(int orderId, double manualDiscount)
        {
            if (orderId <= 0) return;

            lock (_syncLock)
            {
                if (_states.TryGetValue(orderId, out var state))
                {
                    state.ManualDiscountBaseline = Math.Max(0, Math.Round(manualDiscount, 2));
                }
            }
        }

        /// <summary>
        /// Migrates attached customer cards when MergeTables merges sourceOrderId into targetOrderId,
        /// preserving customers from both tables without duplicates.
        /// </summary>
        public static void MigrateOrder(int sourceOrderId, int targetOrderId)
        {
            if (sourceOrderId <= 0 || targetOrderId <= 0 || sourceOrderId == targetOrderId) return;

            lock (_syncLock)
            {
                if (!_states.TryRemove(sourceOrderId, out var sourceState) || sourceState.Attachments.Count == 0)
                {
                    return;
                }

                var targetState = _states.GetOrAdd(targetOrderId, _ => new OrderLoyaltyState
                {
                    ManualDiscountBaseline = 0
                });

                targetState.ManualDiscountBaseline = Math.Round(targetState.ManualDiscountBaseline + sourceState.ManualDiscountBaseline, 2);
                foreach (var att in sourceState.Attachments)
                {
                    if (!targetState.Attachments.Any(t => t.Customer.Id == att.Customer.Id))
                    {
                        targetState.Attachments.Add(att);
                    }
                }
            }
        }

        /// <summary>
        /// Fairly divides net paid total across multiple cards on a single unsplit shared table check
        /// so total credited spend never double-counts café revenue.
        /// </summary>
        public static double CalculateEqualSharePerCustomer(double netPaidTotal, int customerCount)
        {
            if (customerCount <= 1 || netPaidTotal <= 0) return Math.Round(Math.Max(0, netPaidTotal), 2);
            return Math.Round(netPaidTotal / customerCount, 2);
        }
    }
}
