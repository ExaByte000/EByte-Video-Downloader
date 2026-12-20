using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VideoDownlader
{
    public enum DialogKind
    {
        /// <summary>Вопрос с выбором: зелёный «?».</summary>
        Question,
        /// <summary>Информация: зелёный «i».</summary>
        Info,
        /// <summary>Предупреждение: жёлтый «!».</summary>
        Warning,
        /// <summary>Ошибка: красный «✕».</summary>
        Error
    }

    /// <summary>
    /// Окна сообщений в стиле приложения вместо стандартных MessageBox Windows.
    /// </summary>
    public partial class NoticeDialog : Window
    {
        private static readonly Brush WarningBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0xA4, 0x41)));
        private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0x53, 0x4F)));

        private bool _confirmed;

        private NoticeDialog(DialogKind kind, string title, string message, string? note)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;
            if (!string.IsNullOrEmpty(note))
            {
                NoteText.Text = note;
                NoteText.Visibility = Visibility.Visible;
            }

            var (icon, brush) = kind switch
            {
                DialogKind.Warning => ("!", WarningBrush),
                DialogKind.Error => ("✕", ErrorBrush),
                DialogKind.Info => ("i", (Brush)FindResource("AccentBrush")),
                _ => ("?", (Brush)FindResource("AccentBrush"))
            };
            IconText.Text = icon;
            IconCircle.Background = brush;
            Stripe.BorderBrush = brush;
        }

        // ===================== Готовые варианты =====================

        /// <summary>Вопрос «да/нет». Возвращает true, если нажата кнопка подтверждения.</summary>
        public static bool Confirm(Window? owner, DialogKind kind, string title, string message,
            string confirmText, string cancelText = "Отмена", string? note = null)
        {
            var dialog = new NoticeDialog(kind, title, message, note);
            // Опасное действие подтверждается второстепенной кнопкой, безопасный выбор — главная и по Enter
            dialog.AddButton(confirmText, primary: false, isDefault: false, isCancel: false, onClick: () => dialog.Close(confirmed: true));
            dialog.AddButton(cancelText, primary: true, isDefault: true, isCancel: true, onClick: () => dialog.Close(confirmed: false));
            dialog.ShowFor(owner);
            return dialog._confirmed;
        }

        /// <summary>Сообщение с одной кнопкой «OK».</summary>
        public static void Show(Window? owner, DialogKind kind, string title, string message, string? note = null)
        {
            var dialog = new NoticeDialog(kind, title, message, note);
            dialog.AddButton("OK", primary: true, isDefault: true, isCancel: true, onClick: () => dialog.Close(confirmed: true));
            dialog.ShowFor(owner);
        }

        /// <summary>Ошибка: описание, «Подробнее смотрите в логах», кнопки «Открыть лог» и «OK».</summary>
        public static void ShowError(Window? owner, string title, string message, Action openLog)
        {
            var dialog = new NoticeDialog(DialogKind.Error, title, message, "Подробнее смотрите в логах.");
            dialog.AddButton("Открыть лог", primary: false, isDefault: false, isCancel: false, onClick: openLog);
            dialog.AddButton("OK", primary: true, isDefault: true, isCancel: true, onClick: () => dialog.Close(confirmed: true));
            dialog.ShowFor(owner);
        }

        // ===================== Служебное =====================

        private void AddButton(string text, bool primary, bool isDefault, bool isCancel, Action onClick)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 110,
                IsDefault = isDefault,
                IsCancel = isCancel,
                Margin = new Thickness(ButtonsPanel.Children.Count > 0 ? 8 : 0, 0, 0, 0)
            };
            if (!primary)
                button.Style = (Style)FindResource("SecondaryButton");
            button.Click += (_, _) => onClick();
            ButtonsPanel.Children.Add(button);
        }

        private void Close(bool confirmed)
        {
            _confirmed = confirmed;
            Close();
        }

        private void ShowFor(Window? owner)
        {
            if (owner != null && owner.IsLoaded && owner.IsVisible && owner != this)
                Owner = owner;
            else
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowDialog();
        }

        private static Brush Freeze(SolidColorBrush brush)
        {
            brush.Freeze();
            return brush;
        }
    }
}
