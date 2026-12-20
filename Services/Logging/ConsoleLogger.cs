using System;
using System.Text.RegularExpressions;

namespace VideoDownlader.Services.Logging
{
    public sealed class ConsoleLogger : ILogger
    {
        private readonly Action<string> _appendAction;
        private static readonly Regex ProgressLineRegex = 
            new(@"^\[download\]\s+\d{1,3}(?:\.\d+)?%.*\bETA\b.*", 
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public ConsoleLogger(Action<string> appendAction)
        {
            _appendAction = appendAction ?? throw new ArgumentNullException(nameof(appendAction));
        }

        public void Append(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            message = message.Replace("\r", "").TrimEnd('\n');
            _appendAction(message);
        }

        public void AppendOutput(string message)
        {
            Append(message);
        }

        public void AppendError(string message)
        {
            if (!string.IsNullOrEmpty(message))
                Append($"[ERR] {message}");
        }
    }
}