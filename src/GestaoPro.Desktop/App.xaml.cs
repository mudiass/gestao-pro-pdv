using System.Windows;
using GestaoPro.Application.Services;
using GestaoPro.Infrastructure.Persistence;

namespace GestaoPro.Desktop;

public partial class App : global::System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var accountStore = new JsonAccountStore();
        var authentication = new AuthenticationService(accountStore);
        var loginWindow = new LoginWindow(authentication, authentication.HasAccount);
        MainWindow = loginWindow;
        loginWindow.Show();
    }
}
