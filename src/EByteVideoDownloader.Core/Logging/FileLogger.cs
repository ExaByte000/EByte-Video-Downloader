using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace EByteVideoDownloader.Core.Logging
{
    /// <summary>
    /// Лог в файл logs\log.txt рядом с программой. Строки копятся в очереди и дописываются в файл
    /// пачками раз в полсекунды — фоновые потоки yt-dlp не ждут диск.
    /// Когда файл вырастает больше 2 МБ, он переименовывается в log.old.txt (хранится одна старая копия).
    /// </summary>
    public sealed class FileLogger : ILogger, IDisposable
    {
        private const long MaxBytes = 2 * 1024 * 1024;

        private readonly ConcurrentQueue<string> _lines = new();
        private readonly object _writeSync = new();
        private readonly Timer _timer;
        private bool _sessionHeaderWritten;
        private bool _disposed;

        public FileLogger(string folder)
        {
            Folder = folder;
            FilePath = Path.Combine(folder, "log.txt");
            _timer = new Timer(_ => Flush(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
        }

        public string Folder { get; }
        public string FilePath { get; }

        public void Info(string message) => Enqueue(message);
        public void Warn(string message) => Enqueue("[!] " + message);
        public void Error(string message) => Enqueue("[ERR] " + message);

        /// <summary>Немедленно дописывает накопленное в файл (перед открытием лога и при закрытии).</summary>
        public void Flush()
        {
            if (_lines.IsEmpty)
                return;

            lock (_writeSync)
            {
                var sb = new StringBuilder();
                if (!_sessionHeaderWritten)
                {
                    // Разделитель запусков — только если в этот запуск что-то пишется
                    sb.Append(Environment.NewLine)
                      .Append($"════════ Запуск {DateTime.Now:dd.MM.yyyy HH:mm:ss} ════════")
                      .Append(Environment.NewLine);
                }

                while (_lines.TryDequeue(out var line))
                    sb.Append(line).Append(Environment.NewLine);

                try
                {
                    Directory.CreateDirectory(Folder);
                    RotateIfNeeded();
                    File.AppendAllText(FilePath, sb.ToString(), Encoding.UTF8);
                    _sessionHeaderWritten = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Файл занят или диск недоступен — лог не повод мешать работе программы
                    Debug.WriteLine("Не удалось записать лог: " + ex.Message);
                }
            }
        }

        private void RotateIfNeeded()
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists || info.Length < MaxBytes)
                return;

            File.Move(FilePath, Path.Combine(Folder, "log.old.txt"), overwrite: true);
        }

        private void Enqueue(string message)
        {
            if (string.IsNullOrWhiteSpace(message) || _disposed)
                return;

            message = message.Replace("\r", string.Empty).TrimEnd('\n');
            _lines.Enqueue($"{DateTime.Now:HH:mm:ss} {message}");
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _timer.Dispose();
            Flush();
            _disposed = true;
        }
    }
}
