using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using DoubleShoter.Models;
using DoubleShoter.Services;

namespace DoubleShoter.Views
{
    public sealed class LoyaltyTargetOption
    {
        public int TableId { get; init; }
        public int TableNumber { get; init; }
        public int OrderId { get; init; }
        public bool IsTakeaway { get; init; }
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public sealed class RewardChoiceOption
    {
        public CustomerReward? Reward { get; init; }
        public string DisplayLabel { get; init; } = string.Empty;
    }

    public partial class CustomerScanDialog : Window
    {
        private readonly List<LoyaltyTargetOption> _targets;
        private LoyaltyCustomerDetail? _currentDetail;

        public LoyaltyCustomer? SelectedCustomer => _currentDetail?.Customer;
        public CustomerReward? SelectedReward { get; private set; }
        public LoyaltyTargetOption? SelectedTarget { get; private set; }
        public bool OpenCustomerProfileRequested { get; private set; } = false;

        public CustomerScanDialog(string? initialScanOrQuery, List<LoyaltyTargetOption> targets, LoyaltyTargetOption? defaultTarget = null)
        {
            InitializeComponent();
            _targets = targets ?? new List<LoyaltyTargetOption>();

            TargetOrderCombo.ItemsSource = _targets;
            if (defaultTarget != null)
            {
                TargetOrderCombo.SelectedItem = _targets.FirstOrDefault(t => t.TableId == defaultTarget.TableId && t.OrderId == defaultTarget.OrderId)
                    ?? _targets.FirstOrDefault();
            }
            else
            {
                TargetOrderCombo.SelectedItem = _targets.FirstOrDefault();
            }

            Loaded += async (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(initialScanOrQuery))
                {
                    SearchBox.Text = initialScanOrQuery;
                    await LookupAsync(initialScanOrQuery);
                }
                else
                {
                    SearchBox.Focus();
                }
            };
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                try { DragMove(); } catch { }
            }
        }

        private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await LookupAsync(SearchBox.Text);
            }
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            await LookupAsync(SearchBox.Text);
        }

        private async Task LookupAsync(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                StatusText.Text = "يرجى مسح باركود الكرت أو إدخال رقم الجوال أو الاسم.";
                return;
            }

            BindBtn.IsEnabled = false;
            OpenProfileBtn.IsEnabled = false;
            CustomerContentPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = "🔍 جاري البحث عن بطاقة الزبون في السحابة...";

            try
            {
                var detail = await LoyaltyService.Instance.LookupCustomerByScanOrQueryAsync(query.Trim());
                if (detail == null)
                {
                    _currentDetail = null;
                    StatusText.Text = $"⚠️ لم يتم العثور على زبون مطابق لـ ({query.Trim()}). تأكد من تسجيل الزبون في تطبيق ROMA Club.";
                    return;
                }

                _currentDetail = detail;
                BindCustomerDetail(detail);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"⚠️ تعذر الاتصال بسحابة الزبائن: {ex.Message}";
            }
        }

        private void BindCustomerDetail(LoyaltyCustomerDetail detail)
        {
            var c = detail.Customer;
            var s = detail.Settings;

            StatusText.Text = "✅ تم التعرف على بطاقة الزبون بنجاح!";
            CustomerNameText.Text = c.FullName;
            CustomerTierText.Text = c.TierArabic;
            CardCodeText.Text = c.CardCode;
            CustomerMetaText.Text = $"📞 {c.Phone}   •   عدد الزيارات: {c.TotalVisits}   •   إجمالي الإنفاق: {c.TotalSpent:F2} ₪";

            int pointsTarget = Math.Max(1, s.PointsTarget);
            PointsBalanceText.Text = $"{c.Points} / {pointsTarget} نقطة";
            PointsProgressBar.Maximum = pointsTarget;
            PointsProgressBar.Value = Math.Min(pointsTarget, c.Points);

            int stampsTarget = Math.Max(1, s.StampsTarget);
            StampsBalanceText.Text = $"{c.Stamps} / {stampsTarget} أختام";
            StampsProgressBar.Maximum = stampsTarget;
            StampsProgressBar.Value = Math.Min(stampsTarget, c.Stamps);

            var availableRewards = detail.Rewards.Where(r => r.IsAvailable).ToList();
            if (availableRewards.Count > 0)
            {
                RewardsHeaderText.Text = $"🎉 يتوفر {availableRewards.Count} هدية / خصم جاهز للاستخدام الآن:";
                var options = new List<RewardChoiceOption>
                {
                    new() { Reward = null, DisplayLabel = "بدون استخدام هدية الآن (تجميع نقاط/أختام فقط)" }
                };
                options.AddRange(availableRewards.Select(r => new RewardChoiceOption
                {
                    Reward = r,
                    DisplayLabel = $"🎁 {r.SummaryLine}"
                }));

                RewardsCombo.ItemsSource = options;
                RewardsCombo.SelectedIndex = 1; // Highlight first available gift ready for 1-click use!
                RewardsCombo.Visibility = Visibility.Visible;
                NoRewardsText.Visibility = Visibility.Collapsed;
            }
            else
            {
                RewardsHeaderText.Text = "الهدايا والخصومات المتاحة حالياً:";
                RewardsCombo.ItemsSource = null;
                RewardsCombo.Visibility = Visibility.Collapsed;
                NoRewardsText.Visibility = Visibility.Visible;
            }

            CustomerContentPanel.Visibility = Visibility.Visible;
            BindBtn.IsEnabled = _targets.Count > 0;
            OpenProfileBtn.IsEnabled = true;

            if (_targets.Count == 0)
            {
                StatusText.Text = "✅ تم التعرف على الزبون! افتح طاولة أو طلباً سفرياً أولاً للربط، أو افتح ملف الزبون مباشرة.";
            }
        }

        private void BindToOrder_Click(object sender, RoutedEventArgs e)
        {
            if (_currentDetail == null) return;

            SelectedTarget = TargetOrderCombo.SelectedItem as LoyaltyTargetOption;
            if (SelectedTarget == null)
            {
                MessageBox.Show("يرجى اختيار الطاولة أو الطلب السفري أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
                return;
            }

            SelectedReward = (RewardsCombo.SelectedItem as RewardChoiceOption)?.Reward;
            DialogResult = true;
            Close();
        }

        private void OpenProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_currentDetail == null) return;
            OpenCustomerProfileRequested = true;
            DialogResult = false;
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
