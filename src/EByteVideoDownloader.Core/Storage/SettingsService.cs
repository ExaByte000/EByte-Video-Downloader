using System.Diagnostics;
using System.Text.Json;

namespace EByteVideoDownloader.Core.Storage;

public interface ISettingsService
{
    string? LastPath { get; set; }
    int MaxParallel { get; set; }
    string? QualityKey { get; set; }
    bool WholePlaylist { get; set; }

    /// <summary>«ru», «en» или null — как в Windows.</summary>
    string? Language { get; set; }

    bool CheckUpdates { get; set; }

    /// <summary>Сообщение для пользователя, если настройки пришлось сбросить.</summary>
    string? LoadWarning { get; }

    void Save();
}

/// <summary>Настройки в файле settings.json папки данных.</summary>
public sealed class SettingsService : ISettingsService
{
    private readonly string _file;
    private readonly Data _data;

    public SettingsService(string folder)
    {
        _file = Path.Combine(folder, "settings.json");
        _data = Load();
    }

    public string? LoadWarning { get; private set; }

    public string? LastPath
    {
        get => _data.LastPath;
        set => _data.LastPath = value;
    }

    public int MaxParallel
    {
        get => _data.MaxParallel is >= 1 and <= 8 ? _data.MaxParallel : 2;
        set => _data.MaxParallel = value;
    }

    public string? QualityKey
    {
        get => _data.QualityKey;
        set => _data.QualityKey = value;
    }

    public bool WholePlaylist
    {
        get => _data.WholePlaylist;
        set => _data.WholePlaylist = value;
    }

    public string? Language
    {
        get => _data.Language;
        set => _data.Language = value;
    }

    public bool CheckUpdates
    {
        get => _data.CheckUpdates;
        set => _data.CheckUpdates = value;
    }

    public void Save()
    {
        try
        {
            AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(_data, JsonFormat.Readable));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Диск заполнен, нет прав — не повод падать при закрытии
            Debug.WriteLine("Не удалось сохранить настройки: " + ex.Message);
        }
    }

    private Data Load()
    {
        try
        {
            if (!File.Exists(_file))
                return new Data();
            return JsonSerializer.Deserialize<Data>(File.ReadAllText(_file)) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            AtomicFile.SetAside(_file);
            LoadWarning = Loc.T("Settings_Broken");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadWarning = Loc.F("Settings_Unreadable", ex.Message);
        }
        return new Data();
    }

    private sealed class Data
    {
        public string? LastPath { get; set; }
        public int MaxParallel { get; set; } = 2;
        public string? QualityKey { get; set; } = "mp4";
        public bool WholePlaylist { get; set; }
        public string? Language { get; set; }
        public bool CheckUpdates { get; set; } = true;
    }
}
