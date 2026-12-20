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

            string message = (fatal ? "Программа столкнулась с критической ошибкой и будет закрыта." : "Произошла непредвиденная ошибка.")
                             + Environment.NewLine + Environment.NewLine + (ex?.Message ?? "неизвестная ошибка")
                             + (logPath != null ? Environment.NewLine + Environment.NewLine + "Подробности: " + logPath : string.Empty);
            try
            {
                MessageBox.Show(message, "Video Downloader", MessageBoxButton.OK, fatal ? MessageBoxImage.Error : MessageBoxImage.Warning);
            }
            catch
            {
                // если даже окно показать нельзя — остаётся лог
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
