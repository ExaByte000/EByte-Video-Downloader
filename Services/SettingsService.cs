using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace VideoDownlader.Services
{
    /// <summary>
    /// Настройки пользователя в одном файле %LOCALAPPDATA%\VideoDownlader\settings.json.
    ///
    /// Раньше использовались стандартные Properties.Settings из .NET. У них два недостатка:
    /// папка с настройками зависит от пути к exe (перенёс программу — настройки «пропали»),
    /// и без файла VideoDownlader.dll.config рядом с exe сохранённые значения не читаются.
    /// Свой JSON-файл не зависит ни от того, ни от другого.
    /// </summary>
    public sealed class SettingsService : ISettingsService
    {
        // Кириллица в путях пишется как есть, а не как \u041C… — файл можно прочитать и поправить руками
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
        };

        private readonly string _folder;
        private readonly string _file;
        private Data _data;

        public SettingsService()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoDownlader"))
        {
        }

        /// <param name="folder">Папка для settings.json (отдельный параметр — для тестов).</param>
        public SettingsService(string folder)
        {
            _folder = folder;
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

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(_folder);

                // Сначала пишем во временный файл, потом заменяем: если ПК выключится во время записи,
                // старый settings.json останется целым
                string tmp = _file + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_data, JsonOptions), new UTF8Encoding(false));
                File.Move(tmp, _file, overwrite: true);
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
                if (File.Exists(_file))
                {
                    var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(_file));
                    if (data != null)
                        return data;
                    throw new JsonException("пустой файл");
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // Файл повреждён — откладываем его в сторону и начинаем с настроек по умолчанию
                try
                {
                    File.Move(_file, _file + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: true);
                }
                catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
                {
                }
                LoadWarning = "Файл настроек был повреждён и сброшен к значениям по умолчанию.";
                return new Data();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LoadWarning = "Не удалось прочитать настройки, используются значения по умолчанию: " + ex.Message;
                return new Data();
            }

            // settings.json ещё нет — первый запуск новой версии. Переносим настройки из старого формата,
            // чтобы обновление программы не сбрасывало выбранную папку и качество.
            return ImportLegacy() ?? new Data();
        }

        /// <summary>
        /// Берёт самый свежий user.config прошлых версий, в котором пользователь что-то менял.
        /// Файлы только со значениями по умолчанию пропускаем: их создаёт запуск, на котором настройки
        /// как раз «сбросились», и настоящие предпочтения лежат в более старом файле.
        /// </summary>
        private Data? ImportLegacy()
        {
            try
            {
                if (!Directory.Exists(_folder))
                    return null;

                var candidates = Directory.EnumerateFiles(_folder, "user.config", SearchOption.AllDirectories)
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .ToList();

                foreach (var file in candidates)
                {
                    var data = TryReadLegacy(file.FullName);
                    if (data != null && !IsDefault(data))
                        return data;
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static Data? TryReadLegacy(string file)
        {
            try
            {
                var values = new System.Collections.Generic.Dictionary<string, string>();
                foreach (var s in XDocument.Load(file).Descendants("setting"))
                {
                    var name = (string?)s.Attribute("name");
                    if (name != null)
                        values[name] = (string?)s.Element("value") ?? string.Empty;
                }

                var data = new Data();
                if (values.TryGetValue("LastPath", out var path) && path.Length > 0)
                    data.LastPath = path;
                if (values.TryGetValue("QualityKey", out var quality) && quality.Length > 0)
                    data.QualityKey = quality;
                if (values.TryGetValue("MaxParallel", out var parallel) && int.TryParse(parallel, out var n))
                    data.MaxParallel = n;
                if (values.TryGetValue("WholePlaylist", out var whole) && bool.TryParse(whole, out var w))
                    data.WholePlaylist = w;
                return data;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                return null;   // битый старый файл — пробуем следующий
            }
        }

        private static bool IsDefault(Data d)
        {
            string defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            bool pathIsDefault = string.IsNullOrEmpty(d.LastPath)
                                 || string.Equals(d.LastPath, defaultFolder, StringComparison.OrdinalIgnoreCase);
            return pathIsDefault && d.MaxParallel == 2 && d.QualityKey is null or "best" && !d.WholePlaylist;
        }

        private sealed class Data
        {
            public string? LastPath { get; set; }
            public int MaxParallel { get; set; } = 2;
            public string? QualityKey { get; set; } = "best";
            public bool WholePlaylist { get; set; }
        }
    }
}
