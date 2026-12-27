using System.Reflection;
using EByteVideoDownloader.Services;

namespace EByteVideoDownloader.ViewModels;

public sealed record Component(string Name, string License, string Url);

/// <summary>Окно «О программе».</summary>
public sealed class AboutViewModel
{
    public AboutViewModel(IShell shell, Action<string> openFailed)
    {
        OpenCommand = new RelayCommand(p =>
        {
            if (p is string url && !shell.OpenUrl(url))
                openFailed(url);
        });
    }

    public RelayCommand OpenCommand { get; }

    public string Version => Loc.F("About_Version",
        typeof(AboutViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]);

    public IReadOnlyList<Component> Components { get; } = new[]
    {
        new Component("yt-dlp", "GPL v3+", Links.YtDlp),
        new Component("FFmpeg", "GPL v3", Links.Ffmpeg),
        new Component("FFmpeg build (gyan.dev)", "GPL v3", Links.FfmpegBuild),
        new Component("Deno", "MIT", Links.Deno),
        new Component(".NET", "MIT", Links.DotNet),
        new Component("Velopack", "MIT", Links.Velopack),
        new Component("Microsoft WebView2 SDK", "BSD-3-Clause", Links.WebView2),
    };
}
