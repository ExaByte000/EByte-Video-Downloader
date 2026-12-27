using System.Windows;
using EByteVideoDownloader.Services;
using EByteVideoDownloader.Views;
using Microsoft.Extensions.DependencyInjection;

namespace EByteVideoDownloader;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        // До создания любых служб: переносим данные из папки прежнего названия
        AppPaths.MigrateFromOldName();
        // Сначала язык Windows (его используют сообщения при чтении настроек), потом сохранённый выбор
        var system = System.Globalization.CultureInfo.CurrentUICulture;
        Loc.Instance.Culture = Languages.Resolve(null, system);
        new CrashReporter(this).Attach();
        base.OnStartup(e);

        _services = CompositionRoot.Build();
        Loc.Instance.Culture = Languages.Resolve(_services.GetRequiredService<ISettingsService>().Language, system);
        MainWindow = _services.GetRequiredService<MainWindow>();
        MainWindow.Show();

        // Профиль окна входа не нужен: вход хранится отдельно и зашифрованно. Прежние версии оставляли в нём сеанс Google
        var cookies = _services.GetRequiredService<ICookieStore>();
        _ = Task.Run(cookies.ClearBrowserProfile);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();   // в том числе дописывает лог
        base.OnExit(e);
    }
}
