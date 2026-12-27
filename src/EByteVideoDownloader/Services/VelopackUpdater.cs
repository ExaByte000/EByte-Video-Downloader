using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace EByteVideoDownloader.Services;

/// <summary>Обновления из релизов GitHub.</summary>
internal sealed class VelopackUpdater : IAppUpdater
{
    private readonly UpdateManager _manager;
    private UpdateInfo? _update;

    public VelopackUpdater()
    {
        string? feed = typeof(VelopackUpdater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateFeed")?.Value;
        IUpdateSource source = feed != null
            ? new SimpleFileSource(new DirectoryInfo(feed))
            : new GithubSource(Links.Repository, null, false);
        _manager = new UpdateManager(source);
    }

    public bool IsInstalled => _manager.IsInstalled;

    public async Task<string?> CheckAsync()
    {
        _update = await _manager.CheckForUpdatesAsync();
        return _update?.TargetFullRelease.Version.ToString();
    }

    public Task DownloadAsync(Action<int> progress) => _manager.DownloadUpdatesAsync(_update!, progress);

    public void ApplyOnExit() => _manager.WaitExitThenApplyUpdates(_update!.TargetFullRelease, silent: false, restart: true);
}
