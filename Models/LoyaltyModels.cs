using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace DoubleShoter.Models
{
    public sealed class LoyaltySettings
    {
        [JsonPropertyName("id")]
        public int Id { get; set; } = 1;

        [JsonPropertyName("mode")]
        public string Mode { get; set; } = "Points"; // Points, Stamps, Both

        [JsonPropertyName("currency_unit")]
        public double CurrencyUnit { get; set; } = 1.0;

        [JsonPropertyName("points_per_currency")]
        public double PointsPerCurrency { get; set; } = 1.0;

        [JsonPropertyName("points_target")]
        public int PointsTarget { get; set; } = 100;

        [JsonPropertyName("stamp_min_order")]
        public double StampMinOrder { get; set; } = 10.0;

        [JsonPropertyName("stamps_target")]
        public int StampsTarget { get; set; } = 7;

        [JsonPropertyName("auto_reward_type")]
        public string AutoRewardType { get; set; } = "FreeDrink"; // FreeDrink, PercentDiscount, FixedDiscount, CustomGift

        [JsonPropertyName("auto_reward_value")]
        public double AutoRewardValue { get; set; } = 15.0;

        [JsonPropertyName("auto_reward_title")]
        public string AutoRewardTitle { get; set; } = "كاسة مجانية من ROMA Cafe ☕";

        [JsonPropertyName("birthday_reward_enabled")]
        public bool BirthdayRewardEnabled { get; set; } = true;

        [JsonPropertyName("birthday_reward_type")]
        public string BirthdayRewardType { get; set; } = "FreeDrink";

        [JsonPropertyName("birthday_reward_value")]
        public double BirthdayRewardValue { get; set; } = 20.0;

        [JsonPropertyName("birthday_reward_title")]
        public string BirthdayRewardTitle { get; set; } = "🎂 هدية عيد ميلادك من ROMA Cafe!";

        [JsonPropertyName("inactivity_reminder_days")]
        public int InactivityReminderDays { get; set; } = 14;

        [JsonPropertyName("inactivity_reminder_message")]
        public string InactivityReminderMessage { get; set; } = "اشتقنالك في ROMA Cafe ☕ تفضل زورنا واستمتع بأطيب المشروبات والأجواء!";

        [JsonPropertyName("vapid_public_key")]
        public string VapidPublicKey { get; set; } = string.Empty;
    }

    public sealed class LoyaltyCustomer
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("card_code")]
        public string CardCode { get; set; } = string.Empty;

        [JsonPropertyName("full_name")]
        public string FullName { get; set; } = string.Empty;

        [JsonPropertyName("phone")]
        public string Phone { get; set; } = string.Empty;

        [JsonPropertyName("birth_date")]
        public string? BirthDate { get; set; }

        [JsonPropertyName("points")]
        public int Points { get; set; }

        [JsonPropertyName("stamps")]
        public int Stamps { get; set; }

        [JsonPropertyName("total_visits")]
        public int TotalVisits { get; set; }

        [JsonPropertyName("total_spent")]
        public double TotalSpent { get; set; }

        [JsonPropertyName("tier")]
        public string Tier { get; set; } = "Bronze";

        [JsonPropertyName("last_visit_at")]
        public DateTimeOffset? LastVisitAt { get; set; }

        [JsonPropertyName("is_active")]
        public bool IsActive { get; set; } = true;

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }

        [JsonIgnore]
        public string TierArabic => Tier switch
        {
            "VIP" => "👑 VIP",
            "Gold" => "🥇 ذهبي",
            "Silver" => "🥈 فضي",
            _ => "🥉 برونزي"
        };

        [JsonIgnore]
        public string LastVisitDisplay => LastVisitAt.HasValue
            ? LastVisitAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : "لا توجد زيارات بعد";

        [JsonIgnore]
        public string BirthDateDisplay => string.IsNullOrWhiteSpace(BirthDate) ? "غير محدد" : BirthDate;
    }

    public sealed class CustomerReward
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("customer_id")]
        public long CustomerId { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("reward_type")]
        public string RewardType { get; set; } = "FreeDrink";

        [JsonPropertyName("reward_value")]
        public double RewardValue { get; set; }

        [JsonPropertyName("source")]
        public string Source { get; set; } = "Manual";

        [JsonPropertyName("notes")]
        public string Notes { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = "Available"; // Available, Redeemed, Expired, Revoked

        [JsonPropertyName("expires_at")]
        public DateTimeOffset? ExpiresAt { get; set; }

        [JsonPropertyName("redeemed_at")]
        public DateTimeOffset? RedeemedAt { get; set; }

        [JsonPropertyName("created_by")]
        public string CreatedBy { get; set; } = "System";

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }

        [JsonIgnore]
        public bool IsAvailable => string.Equals(Status, "Available", StringComparison.OrdinalIgnoreCase) &&
                                   (!ExpiresAt.HasValue || ExpiresAt.Value > DateTimeOffset.UtcNow);

        [JsonIgnore]
        public string TypeDisplay => RewardType switch
        {
            "FreeDrink" => RewardValue > 0 ? $"☕ مشروب/كاسة مجانية (حتى {RewardValue:F0} ₪)" : "☕ مشروب/كاسة مجانية",
            "PercentDiscount" => $"🏷️ خصم {RewardValue:F0}%",
            "FixedDiscount" => $"💰 خصم {RewardValue:F2} ₪",
            _ => RewardValue > 0 ? $"🎁 هدية خاصة ({RewardValue:F2} ₪)" : "🎁 هدية خاصة"
        };

        [JsonIgnore]
        public string StatusDisplay => Status switch
        {
            "Available" => "متاحة الآن",
            "Redeemed" => "تم الاستخدام",
            "Expired" => "منتهية الصلاحية",
            "Revoked" => "ملغاة",
            _ => Status
        };

        [JsonIgnore]
        public string SummaryLine => $"{Title} — {TypeDisplay}";
    }

    public sealed class LoyaltyTransaction
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("customer_id")]
        public long CustomerId { get; set; }

        [JsonPropertyName("tx_type")]
        public string TxType { get; set; } = string.Empty;

        [JsonPropertyName("points_delta")]
        public int PointsDelta { get; set; }

        [JsonPropertyName("stamps_delta")]
        public int StampsDelta { get; set; }

        [JsonPropertyName("order_total")]
        public double OrderTotal { get; set; }

        [JsonPropertyName("order_id")]
        public long? OrderId { get; set; }

        [JsonPropertyName("table_number")]
        public int? TableNumber { get; set; }

        [JsonPropertyName("notes")]
        public string Notes { get; set; } = string.Empty;

        [JsonPropertyName("created_by")]
        public string CreatedBy { get; set; } = string.Empty;

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }

        [JsonIgnore]
        public string CreatedAtDisplay => CreatedAt.HasValue
            ? CreatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : string.Empty;

        [JsonIgnore]
        public string DeltaSummary
        {
            get
            {
                var parts = new List<string>();
                if (PointsDelta != 0) parts.Add($"{(PointsDelta > 0 ? "+" : "")}{PointsDelta} نقطة");
                if (StampsDelta != 0) parts.Add($"{(StampsDelta > 0 ? "+" : "")}{StampsDelta} ختم");
                if (OrderTotal > 0) parts.Add($"{OrderTotal:F2} ₪");
                return parts.Count > 0 ? string.Join(" • ", parts) : "—";
            }
        }
    }

    public sealed class LoyaltyNotification
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("customer_id")]
        public long? CustomerId { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("body")]
        public string Body { get; set; } = string.Empty;

        [JsonPropertyName("notif_type")]
        public string NotifType { get; set; } = "Offer";

        [JsonPropertyName("is_read")]
        public bool IsRead { get; set; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }

        [JsonIgnore]
        public string ScopeDisplay => CustomerId.HasValue ? $"زبون #{CustomerId.Value}" : "📢 جميع الزبائن";

        [JsonIgnore]
        public string CreatedAtDisplay => CreatedAt.HasValue
            ? CreatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : string.Empty;
    }

    public sealed record LoyaltyCustomerDetail(
        LoyaltyCustomer Customer,
        LoyaltySettings Settings,
        List<CustomerReward> Rewards,
        List<LoyaltyTransaction> Transactions);

    public sealed record LoyaltyEarnCalculation(int PointsEarned, int StampsEarned);

    public sealed record LoyaltyOrderAwardResult(
        bool Ok,
        int PointsEarned,
        int StampsEarned,
        int NewPoints,
        int NewStamps,
        string Tier,
        int UnlockedCount,
        string? UnlockedTitle,
        string? RedeemedTitle,
        string? NotificationTitle,
        string? NotificationBody,
        string? ErrorMessage = null);

    public sealed class OrderLoyaltyAttachment
    {
        public LoyaltyCustomer Customer { get; set; } = new();
        public CustomerReward? SelectedReward { get; set; }
        public double RewardDiscountAmount { get; set; }
    }
}
