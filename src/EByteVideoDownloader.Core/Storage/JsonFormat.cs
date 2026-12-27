using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace EByteVideoDownloader.Core.Storage;

internal static class JsonFormat
{
    /// <summary>Кириллица пишется как есть, чтобы файл можно было прочитать и поправить руками.</summary>
    public static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };
}
