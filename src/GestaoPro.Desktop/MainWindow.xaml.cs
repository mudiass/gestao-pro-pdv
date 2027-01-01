using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GestaoPro.Application.Abstractions;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;
using GestaoPro.Desktop.ViewModels;

namespace GestaoPro.Desktop;

public partial class MainWindow : Window
{
    public MainWindow(
        StoreProfile storeProfile,
        string ownerName,
        string username,
        string role,
        AuthenticationService authentication,
        IStoreDataStore dataStore,
        StoreProfileService profileService,
        ApiDesktopSession? apiSession)
    {
        InitializeComponent();
        DataContext = new MainViewModel(
            storeProfile,
            ownerName,
            username,
            role,
            authentication,
            dataStore,
            profileService,
            apiSession,
            () => MessageBox.Show(
                "A restauração substituirá os dados atuais deste negócio pelo conteúdo do backup. Deseja continuar?",
                "Confirmar restauração",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes,
            () => MessageBox.Show(
                "A venda selecionada será cancelada, o estoque será restituído e o saldo esperado do caixa será ajustado. Deseja continuar?",
                "Confirmar cancelamento",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes);
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SettingsPage.PropertyChanged += (_, eventArgs) =>
            {
                if (eventArgs.PropertyName == nameof(SettingsPageViewModel.NewUserPassword) &&
                    viewModel.SettingsPage.NewUserPassword.Length == 0)
                {
                    FindVisualChild<PasswordBox>(this, "NewUserPasswordBox")?.Clear();
                }
            };
        }
    }

    private void BarcodeScannerTextBox_OnLoaded(object sender, RoutedEventArgs e)
    {
        var scannerTextBox = (TextBox)sender;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (scannerTextBox.IsLoaded)
            {
                scannerTextBox.Focus();
            }
        }));
    }

    private void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel mainViewModel ||
            mainViewModel.CurrentPage != mainViewModel.PointOfSalePage)
        {
            return;
        }

        var pointOfSale = mainViewModel.PointOfSalePage;
        switch (e.Key)
        {
            case Key.F2:
                FindVisualChild<TextBox>(this, "ProductSearchTextBox")?.Focus();
                e.Handled = true;
                break;
            case Key.F3:
                pointOfSale.AddToCartCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete when pointOfSale.SelectedLine is not null &&
                                 Keyboard.FocusedElement is not (TextBoxBase or ComboBox):
                pointOfSale.RemoveFromCartCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F4:
                pointOfSale.CompleteSaleCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape when pointOfSale.SearchText.Length > 0:
                pointOfSale.SearchText = string.Empty;
                e.Handled = true;
                break;
            case Key.Escape when pointOfSale.ScannedBarcode.Length > 0:
                pointOfSale.ScannedBarcode = string.Empty;
                e.Handled = true;
                break;
        }
    }

    private void BarcodeScannerTextBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainViewModel mainViewModel)
        {
            return;
        }

        mainViewModel.PointOfSalePage.ProcessBarcodeCommand.Execute(null);
        e.Handled = true;
    }

    private void NewUserPasswordBox_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SettingsPage.NewUserPassword = ((PasswordBox)sender).Password;
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T element && element.Name == name)
            {
                return element;
            }
            var descendant = FindVisualChild<T>(child, name);
            if (descendant is not null)
            {
                return descendant;
            }
        }
        return null;
    }
}