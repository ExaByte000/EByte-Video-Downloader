using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace VideoDownlader
{
    public partial class App : System.Windows.Application
    {
        private static int _reported;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Любая неперехваченная ошибка: показываем понятное сообщение и пишем отчёт, а не просто «вылетаем»
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) => Report(args.ExceptionObject as Exception, fatal: true);
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                WriteCrashLog(args.Exception);
                args.SetObserved();   // фоновая ошибка не должна убивать программу
            };

            base.OnStartup(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // Ошибка в обработчике кнопки и т.п. — программа может продолжать работать
            e.Handled = true;
            Report(e.Exception, fatal: false);
        }

        private static void Report(Exception? ex, bool fatal)
        {
            string? logPath = WriteCrashLog(ex);

            // Не показываем десятки окон подряд, если ошибка повторяется
            if (Interlocked.Exchange(ref _reported, 1) == 1 && !fatal)
                return;

            string title = fatal ? "Критическая ошибка" : "Непредвиденная ошибка";
            string message = (fatal ? "Программа будет закрыта. " : string.Empty) + (ex?.Message ?? "неизвестная ошибка");
            string? note = logPath != null ? "Подробности записаны в " + logPath : null;
            try
            {
                // Окно в стиле программы; если ресурсы приложения недоступны (очень ранняя ошибка) — стандартное
                if (Current?.Resources.Contains("AccentBrush") == true)
                    NoticeDialog.Show(Current.MainWindow, DialogKind.Error, title, message, note);
                else
                    MessageBox.Show(title + Environment.NewLine + Environment.NewLine + message +
                                    (note != null ? Environment.NewLine + Environment.NewLine + note : string.Empty),
                        "Video Downloader", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                try
                {
                    MessageBox.Show(title + Environment.NewLine + Environment.NewLine + message, "Video Downloader",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch
                {
                    // если даже окно показать нельзя — остаётся лог
                }
            }
            finally
            {
                if (!fatal)
                    Interlocked.Exchange(ref _reported, 0);
            }
        }

        private static string? WriteCrashLog(Exception? ex)
        {
            try
            {
                // Рядом с обычным логом — в папке logs возле программы
                string dir = VideoDownlader.Services.AppPaths.LogsFolder;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "errors.log");

                // Лог не растёт бесконечно
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                    File.Delete(path);

                File.AppendAllText(path, $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}", Encoding.UTF8);
                return path;
            }
            catch
            {
                return null;
            }
        }
    }
}
