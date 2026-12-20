using System;

namespace VideoDownlader.Services.Logging
{
    public interface ILogger
    {
        void Append(string message);
        void AppendOutput(string message);
        void AppendError(string message);
    }
}