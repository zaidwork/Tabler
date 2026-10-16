using System;
using System.Collections.Generic;
using System.Windows;
using DoubleShoter.Views;

namespace DoubleShoter.Helpers
{
    public static class ToastManager
    {
        private static readonly List<ToastWindow> OpenToasts = new();
        private static readonly object LockObj = new();

        public static void ShowSuccess(string message, string title = "تمت العملية بنجاح")
        {
            if (Application.Current == null) return;
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                SoundHelper.PlaySuccess();
                ShowToast(message, title, isSuccess: true);
            }));
        }

        public static void ShowError(string message, string title = "تم إلغاء العملية")
        {
            if (Application.Current == null) return;
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                SoundHelper.PlayReject();
                ShowToast(message, title, isSuccess: false);
            }));
        }

        private static void ShowToast(string message, string title, bool isSuccess)
        {
            lock (LockObj)
            {
                var toast = new ToastWindow(message, title, isSuccess);
                
                toast.Closed += (s, e) =>
                {
                    lock (LockObj)
                    {
                        OpenToasts.Remove(toast);
                        RearrangeToasts();
                    }
                };

                // Position initially at the correct Y-level
                double screenWidth = SystemParameters.WorkArea.Width;
                double targetX = screenWidth - 340;
                double startY = 30;
                double targetY = startY + OpenToasts.Count * 90; // 80 height + 10 gap
                
                toast.Top = targetY;
                toast.Left = screenWidth; // start off-screen right
                
                OpenToasts.Add(toast);
                toast.Show();
                
                RearrangeToasts();
            }
        }

        private static void RearrangeToasts()
        {
            lock (LockObj)
            {
                double screenWidth = SystemParameters.WorkArea.Width;
                double targetX = screenWidth - 340;
                double startY = 30;

                for (int i = 0; i < OpenToasts.Count; i++)
                {
                    var toast = OpenToasts[i];
                    double targetY = startY + i * 90;
                    toast.AnimateToY(targetX, targetY);
                }
            }
        }
    }
}
