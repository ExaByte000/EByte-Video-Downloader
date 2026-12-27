using EByteVideoDownloader.ViewModels;
using EByteVideoDownloader.Views;
using Microsoft.Extensions.DependencyInjection;

namespace EByteVideoDownloader.Services;

/// <summary>Единственное место, где решается, какие реализации используются.</summary>
internal static class CompositionRoot
{
    public static ServiceProvider Build()
    {
        var services = new ServiceCollection();

        string? installRoot = AppPaths.InstallRoot(AppContext.BaseDirectory);
        services.AddSingleton(ToolPaths.Locate(AppContext.BaseDirectory,
            installRoot != null ? Path.Combine(installRoot, "tools") : null));
        services.AddSingleton<YtDlpRunner>();
        services.AddSingleton(_ => new FileLogger(AppPaths.LogsFolder));
        services.AddSingleton<ILogger>(p => p.GetRequiredService<FileLogger>());

        services.AddSingleton<ISettingsService>(_ => new SettingsService(AppPaths.DataFolder));
        services.AddSingleton<IHistoryStore>(_ => new HistoryStore(AppPaths.DataFolder));
        services.AddSingleton<ICookieStore>(_ => new CookieStore(AppPaths.DataFolder));
        services.AddSingleton<ICookieSource>(p => p.GetRequiredService<ICookieStore>());
        services.AddSingleton<ITempFolders, TempFolderService>();

        services.AddSingleton<IUrlClassifier, UrlClassifier>();
        services.AddSingleton<FormatListBuilder>();
        services.AddSingleton<IErrorExplainer>(p => new ErrorExplainer(
            () => p.GetRequiredService<ICookieStore>().IsSignedIn,
            p.GetRequiredService<ToolPaths>().Deno != null));
        services.AddSingleton<IDownloader, YtDlpDownloader>();
        services.AddSingleton<IMediaInfoProvider, YtDlpMediaInfoProvider>();
        services.AddSingleton<IToolUpdater, YtDlpUpdater>();
        services.AddSingleton<DownloadQueue>();
        services.AddSingleton<DownloadSubmitter>();

        services.AddSingleton<IDialogs, Dialogs>();
        services.AddSingleton<IShell, Shell>();
        services.AddSingleton<IAppUpdater, VelopackUpdater>();
        services.AddSingleton<AppUpdateViewModel>();
        services.AddSingleton<ToolUpdateViewModel>();
        services.AddSingleton<IScheduler, DispatcherScheduler>();
        services.AddSingleton<NotificationCenter>();
        services.AddSingleton<LinkViewModel>();
        services.AddSingleton<AccountViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }
}
