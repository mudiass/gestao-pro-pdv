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
        var apiBaseUrl = Environment.GetEnvironmentVariable("GESTAOPRO_API_URL");
        var loginWindow = new LoginWindow(authentication, authentication.HasAccount, apiBaseUrl);
        MainWindow = loginWindow;
        loginWindow.Show();
    }
}
