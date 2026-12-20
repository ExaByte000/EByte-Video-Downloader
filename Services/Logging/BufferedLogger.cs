using System;
using System.Collections.Concurrent;
using System.Text;

namespace VideoDownlader.Services.Logging
{
    /// <summary>
    /// Потокобезопасный лог: строки копятся в очереди и забираются UI пачками по таймеру.
    /// Так фоновые потоки yt-dlp не ждут отрисовку, а интерфейс не перерисовывается на каждую строку.
    /// </summary>
    public sealed class BufferedLogger : ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public void Info(string message) => Enqueue(message);
        public void Warn(string message) => Enqueue("[!] " + message);
        public void Error(string message) => Enqueue("[ERR] " + message);

        /// <summary>Забирает накопленные строки, или null, если их нет.</summary>
        public string? Drain()
        {
            if (_lines.IsEmpty)
                return null;

            var sb = new StringBuilder();
            while (_lines.TryDequeue(out var line))
            {
                if (sb.Length > 0)
                    sb.Append(Environment.NewLine);
                sb.Append(line);
            }
            return sb.ToString();
        }

        private void Enqueue(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            message = message.Replace("\r", string.Empty).TrimEnd('\n');
            _lines.Enqueue($"{DateTime.Now:HH:mm:ss} {message}");
        }
    }
}
