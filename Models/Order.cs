using System;

namespace DoubleShoter.Models
{
    public class Order
    {
        public int Id { get; set; }
        public int TableId { get; set; }
        public int CashierId { get; set; }
        public string ItemsJson { get; set; } = "[]"; // Serialized OrderItem list
        public double Total { get; set; }
        public string PaymentMethod { get; set; } = "Cash"; // "Cash" or "Card"
        public string Status { get; set; } = "Active"; // "Active" or "Completed"
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime? CompletedAt { get; set; }
        public double Discount { get; set; } = 0;
        public string Notes { get; set; } = string.Empty;
    }

    public class OrderItem
    {
        public int ProductId { get; set; }
        public string NameAr { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public double Price { get; set; } // price per unit when ordered
        public string Modifiers { get; set; } = string.Empty; // selected modifiers comma-separated
        public string SelectedSize { get; set; } = string.Empty; // selected size (e.g. "M", "L", "سنجل", "دبل")
        public string Note { get; set; } = string.Empty; // Custom note for this item (e.g. "سكر خفيف")
    }
}
