using Velopack;

namespace EByteVideoDownloader;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Должно быть первым: установщик запускает программу со служебными ключами, окно тогда не нужно
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => new CookieStore(AppPaths.DataFolder).SignOut())   // вход не оставляем
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
