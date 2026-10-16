using System;

namespace DoubleShoter.Models
{
    public class ShiftReportRow
    {
        public int Id { get; set; }
        public int CashierId { get; set; }
        public string CashierName { get; set; } = string.Empty;
        public DateTime StartTime { get; set; }
        public DateTime? EndTime { get; set; }
        public double StartingCash { get; set; }
        public double? EndingCash { get; set; }
        public string Status { get; set; } = "Open";
        public double ShiftSales { get; set; }
        public double CashSales { get; set; }
        public double CardSales { get; set; }
        public double DebtSales { get; set; }
        public double DebtCashPayments { get; set; }
        public double DebtCardPayments { get; set; }
        public double TotalExpenses { get; set; }

        public double StoredExpectedCash { get; set; }
        public double StoredShortageOverage { get; set; }

        public double ExpectedEndingCash => Status == "Closed" ? StoredExpectedCash : (StartingCash + CashSales + DebtCashPayments - TotalExpenses);
        
        public double? Discrepancy => Status == "Closed" ? StoredShortageOverage : (EndingCash.HasValue ? EndingCash.Value - ExpectedEndingCash : (double?)null);

        public bool IsDiscrepancyNegative => Discrepancy.HasValue && Discrepancy.Value < -0.01;
        public bool IsDiscrepancyPositive => Discrepancy.HasValue && Discrepancy.Value > 0.01;
        public bool HasDiscrepancy => Discrepancy.HasValue && Math.Abs(Discrepancy.Value) > 0.01;

        public string DurationDisplay
        {
            get
            {
                var end = EndTime ?? DateTime.Now;
                var duration = end - StartTime;
                
                string result = "";
                int hours = (int)duration.TotalHours;
                if (hours > 0)
                {
                    result += $"{hours} ساعة و ";
                }
                result += $"{duration.Minutes} دقيقة و {duration.Seconds} ثانية";
                return result;
            }
        }

        public string DurationSimple => (EndTime != null) ? 
            $"{(int)(EndTime.Value - StartTime).TotalHours:D2}:{ (EndTime.Value - StartTime).Minutes:D2}:{ (EndTime.Value - StartTime).Seconds:D2}" :
            $"{(int)(DateTime.Now - StartTime).TotalHours:D2}:{ (DateTime.Now - StartTime).Minutes:D2}:{ (DateTime.Now - StartTime).Seconds:D2} (نشطة)";
    }
}
