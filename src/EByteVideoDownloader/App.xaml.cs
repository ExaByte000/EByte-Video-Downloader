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
        new CrashReporter(this).Attach();
        base.OnStartup(e);

        _services = CompositionRoot.Build();
        MainWindow = _services.GetRequiredService<MainWindow>();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();   // в том числе дописывает лог
        base.OnExit(e);
    }
}
