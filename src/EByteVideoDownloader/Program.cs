using Velopack;

namespace EByteVideoDownloader;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Должно быть первым: установщик запускает программу со служебными ключами, окно тогда не нужно
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>   // при удалении не оставляем ни входа, ни временных файлов
            {
                new CookieStore(AppPaths.DataFolder).SignOut();
                new TempFolderService().CleanupStaleTempFolders();
            })
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
