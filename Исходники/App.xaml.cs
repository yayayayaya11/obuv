using System.Windows;

namespace Obuv;

public partial class App : Application
{
    private Database? database;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Главное окно открывается после подключения к Obuv в LocalDB.
        try
        {
            database = new Database();
            MainWindow = new MainWindow(new Shop(database));
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
        }
        catch
        {
            Ui.Error("Проверьте, что база Obuv доступна в (localdb)\\MSSQLLocalDB под текущей учётной записью Windows, "
                + "а папка assets находится рядом с Obuv.exe.", "Ошибка запуска");
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        database?.Dispose();
        base.OnExit(e);
    }
}
