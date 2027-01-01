using System.IO;
using System.Windows;
using System.Windows.Controls;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using GestaoPro.Desktop.ViewModels;
using GestaoPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace GestaoPro.Desktop;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;
    private readonly AuthenticationService _authentication;

    public LoginWindow(AuthenticationService authentication, bool hasAccount, string? apiBaseUrl)
    {
        InitializeComponent();
        _authentication = authentication;
        _viewModel = new LoginViewModel(
            authentication,
            OnAuthenticated,
            ShowRecoveryCode,
            hasAccount,
            apiBaseUrl);
        _viewModel.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(LoginViewModel.IsResetMode) && !_viewModel.IsResetMode)
            {
                ResetPasswordBox.Clear();
                ConfirmResetPasswordBox.Clear();
            }
        };
        DataContext = _viewModel;
    }

    private void OnAuthenticated(StoreProfile store, string ownerName)
    {
        try
        {
            IStoreDataStore dataStore;
            if (_viewModel.ApiSession is not null)
            {
                dataStore = new ApiStoreDataStore(_viewModel.ApiSession);
            }
            else
            {
                dataStore = new SqliteStoreDataStore(store.Id);
            }
            var profileService = new StoreProfileService(new JsonAccountStore());
            var mainWindow = new MainWindow(
                store,
                ownerName,
                _viewModel.CurrentUsername,
                _viewModel.CurrentRole,
                _authentication,
                dataStore,
                profileService,
                _viewModel.ApiSession);
            global::System.Windows.Application.Current.MainWindow = mainWindow;
            mainWindow.Show();
            Close();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            MessageBox.Show(
                $"Não foi possível abrir os dados locais deste negócio: {exception.Message}",
                "GestãoPro",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static void ShowRecoveryCode(string code)
    {
        MessageBox.Show(
            $"Sua chave de recuperação é:\n\n{code}\n\nGuarde-a em local seguro, fora deste computador. Ela será exibida somente agora e é necessária para redefinir a senha.",
            "Chave de recuperação",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void LoginPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = ((PasswordBox)sender).Password;
    }

    private void RegisterPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = ((PasswordBox)sender).Password;
    }

    private void ConfirmPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.ConfirmPassword = ((PasswordBox)sender).Password;
    }

    private void ResetPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.NewPassword = ((PasswordBox)sender).Password;
    }

    private void ConfirmResetPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.ConfirmResetPassword = ((PasswordBox)sender).Password;
    }
}
