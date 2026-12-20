using System;
using System.Windows;

namespace VideoDownlader
{
    /// <summary>Небольшое окно ошибки: что случилось и что делать. Подробности — в логе.</summary>
    public partial class NoticeDialog : Window
    {
        private readonly Action _openLog;

        private NoticeDialog(string title, string message, Action openLog)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;
            _openLog = openLog;
        }

        public static void ShowError(Window owner, string title, string message, Action openLog)
        {
            var dialog = new NoticeDialog(title, message, openLog);
            if (owner.IsLoaded && owner.IsVisible)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowDialog();
        }

        private void OpenLogClick(object sender, RoutedEventArgs e) => _openLog();

        private void OkClick(object sender, RoutedEventArgs e) => Close();
    }
}
