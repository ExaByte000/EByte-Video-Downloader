using System.ComponentModel;

namespace EByteVideoDownloader.ViewModels
{
    public enum NoticeLevel
    {
        /// <summary>Сообщение «для сведения», исчезает само.</summary>
        Info,
        /// <summary>Стоит обратить внимание, но работа не остановлена.</summary>
        Warning,
        /// <summary>Что-то не получилось.</summary>
        Error
    }

    /// <summary>Карточка-уведомление в правом нижнем углу окна.</summary>
    public sealed class Notice : INotifyPropertyChanged
    {
        private string _text;

        public Notice(NoticeLevel level, string text, bool showLogLink = false)
        {
            Level = level;
            _text = text;
            ShowLogLink = showLogLink;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public NoticeLevel Level { get; }

        /// <summary>Показывать ссылку «Подробнее — в логе».</summary>
        public bool ShowLogLink { get; }

        public string Text
        {
            get => _text;
            set
            {
                if (_text == value)
                    return;
                _text = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }
    }
}
