using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;

namespace VideoDownlader.Services
{
    /// <summary>
    /// Настройки пользователя. Файл user.config может оказаться повреждён (выключение ПК во время
    /// сохранения, ручная правка) — тогда программа не падает, а сбрасывает его к значениям по умолчанию.
    /// </summary>
    public sealed class SettingsService : ISettingsService
    {
        private readonly Properties.Settings? _settings;

        public SettingsService()
        {
            _settings = Load();
        }

        /// <summary>Сообщение для пользователя, если настройки пришлось сбросить.</summary>
        public string? LoadWarning { get; private set; }

        public string? LastPath
        {
            get => Read(s => s.LastPath, null);
            set => Write(s => s.LastPath = value ?? string.Empty);
        }

        public int MaxParallel
        {
            get => Read(s => s.MaxParallel, 2);
            set => Write(s => s.MaxParallel = value);
        }

        public string? QualityKey
        {
            get => Read(s => s.QualityKey, null);
            set => Write(s => s.QualityKey = value ?? string.Empty);
        }

        public bool WholePlaylist
        {
            get => Read(s => s.WholePlaylist, false);
            set => Write(s => s.WholePlaylist = value);
        }

        public void Save()
        {
            if (_settings == null)
                return;

            try
            {
                _settings.Save();
            }
            catch (Exception ex) when (ex is ConfigurationException or IOException or UnauthorizedAccessException)
            {
                // Не удалось сохранить (диск заполнен, нет прав) — не повод падать при закрытии
                Debug.WriteLine("Не удалось сохранить настройки: " + ex.Message);
            }
        }

        private Properties.Settings? Load()
        {
            // Проверяем user.config ДО первого обращения к Settings: если система конфигурации .NET
            // один раз упала на битом файле, она запоминает ошибку до конца работы программы.
            PreflightUserConfig();

            var settings = Properties.Settings.Default;
            try
            {
                _ = settings.LastPath;   // первое обращение читает user.config
                return settings;
            }
            catch (ConfigurationException ex)
            {
                LoadWarning = "Не удалось прочитать настройки, используются значения по умолчанию: " + ex.Message;
                return null;
            }
        }

        private void PreflightUserConfig()
        {
            try
            {
                // OpenExeConfiguration не трогает общий кэш конфигурации — безопасно «попробовать» файл
                ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
            }
            catch (ConfigurationErrorsException ex)
            {
                string? file = ex.Filename ?? (ex.InnerException as ConfigurationErrorsException)?.Filename;
                try
                {
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        // Не удаляем, а откладываем в сторону — вдруг пользователю он нужен
                        File.Move(file, file + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: true);
                        LoadWarning = "Файл настроек был повреждён и сброшен к значениям по умолчанию.";
                    }
                }
                catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine("Не удалось убрать повреждённый user.config: " + moveEx.Message);
                }
            }
        }

        private T Read<T>(Func<Properties.Settings, T> getter, T fallback)
        {
            if (_settings == null)
                return fallback;
            try
            {
                return getter(_settings);
            }
            catch (Exception ex) when (ex is ConfigurationException or InvalidCastException or NullReferenceException)
            {
                return fallback;
            }
        }

        private void Write(Action<Properties.Settings> setter)
        {
            if (_settings == null)
                return;
            try
            {
                setter(_settings);
            }
            catch (ConfigurationException)
            {
            }
        }
    }
}
