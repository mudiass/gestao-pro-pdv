using System.Collections.ObjectModel;
using System.Windows.Input;
using GestaoPro.Application.Services;
using GestaoPro.Core.Entities;

namespace GestaoPro.Desktop.ViewModels;

public sealed class LoginViewModel : ObservableViewModel
{
    private readonly AuthenticationService _authentication;
    private readonly ApiDesktopSession? _api;
    private readonly Action<StoreProfile, string> _authenticated;
    private readonly Action<string> _recoveryCodeIssued;
    private bool _isRegistrationMode;
    private bool _isResetMode;
    private string _ownerName = string.Empty;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private string _confirmPassword = string.Empty;
    private string _storeName = string.Empty;
    private string _businessType = string.Empty;
    private string _document = string.Empty;
    private string _phone = string.Empty;
    private string _address = string.Empty;
    private string _recoveryCode = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmResetPassword = string.Empty;
    private string _feedback = string.Empty;
    private string _currentUsername = string.Empty;
    private string _currentRole = "Administrador";

    public ObservableCollection<string> BusinessTypes { get; } =
    [
        "Loja de roupas",
        "Mercado",
        "Papelaria",
        "Loja de variedades",
        "Loja de materiais de construção",
        "Cosméticos e beleza",
        "Outro"
    ];

    public ICommand LoginCommand { get; }
    public ICommand RegisterCommand { get; }
    public ICommand ResetPasswordCommand { get; }
    public ICommand ShowResetPasswordCommand { get; }
    public ICommand ShowLoginCommand { get; }
    public ICommand ShowRegistrationCommand { get; }
    public bool HasAccount { get; }

    public bool IsRegistrationMode
    {
        get => _isRegistrationMode;
        private set
        {
            if (SetProperty(ref _isRegistrationMode, value))
            {
                OnPropertyChanged(nameof(IsLoginMode));
                OnPropertyChanged(nameof(IsResetMode));
                Feedback = string.Empty;
            }
        }
    }

    public bool IsLoginMode => !IsRegistrationMode && !_isResetMode;
    public bool IsResetMode => _isResetMode;
    public ApiDesktopSession? ApiSession => _api;
    public string OwnerName { get => _ownerName; set => SetProperty(ref _ownerName, value); }
    public string Username { get => _username; set => SetProperty(ref _username, value); }
    public string Password { get => _password; set => SetProperty(ref _password, value); }
    public string ConfirmPassword { get => _confirmPassword; set => SetProperty(ref _confirmPassword, value); }
    public string StoreName { get => _storeName; set => SetProperty(ref _storeName, value); }
    public string BusinessType { get => _businessType; set => SetProperty(ref _businessType, value); }
    public string Document { get => _document; set => SetProperty(ref _document, value); }
    public string Phone { get => _phone; set => SetProperty(ref _phone, value); }
    public string Address { get => _address; set => SetProperty(ref _address, value); }
    public string RecoveryCode { get => _recoveryCode; set => SetProperty(ref _recoveryCode, value); }
    public string NewPassword { get => _newPassword; set => SetProperty(ref _newPassword, value); }
    public string ConfirmResetPassword { get => _confirmResetPassword; set => SetProperty(ref _confirmResetPassword, value); }
    public string Feedback { get => _feedback; private set => SetProperty(ref _feedback, value); }
    public string CurrentUsername => _currentUsername;
    public string CurrentRole => _currentRole;

    public LoginViewModel(
        AuthenticationService authentication,
        Action<StoreProfile, string> authenticated,
        Action<string> recoveryCodeIssued,
        bool hasAccount,
        string? apiBaseUrl = null)
    {
        _authentication = authentication;
        if (!string.IsNullOrWhiteSpace(apiBaseUrl))
        {
            _api = new ApiDesktopSession(apiBaseUrl);
        }
        _authenticated = authenticated;
        _recoveryCodeIssued = recoveryCodeIssued;
        if (_api is null)
        {
            HasAccount = hasAccount;
            _isRegistrationMode = !hasAccount;
        }
        else
        {
            var bootstrapStatus = _api.GetBootstrapStatus();
            HasAccount = !bootstrapStatus.Succeeded || bootstrapStatus.HasAccount;
            _isRegistrationMode = bootstrapStatus.Succeeded && !bootstrapStatus.HasAccount;
            if (!bootstrapStatus.Succeeded)
            {
                _feedback = bootstrapStatus.Message;
            }
        }
        LoginCommand = new RelayCommand(_ => Login());
        RegisterCommand = new RelayCommand(_ => Register());
        ResetPasswordCommand = new RelayCommand(_ => ResetPassword());
        ShowResetPasswordCommand = new RelayCommand(_ => SetMode(isReset: true));
        ShowLoginCommand = new RelayCommand(_ => SetMode(isReset: false));
        ShowRegistrationCommand = new RelayCommand(_ => SetRegistrationMode());
    }

    private void SetMode(bool isReset)
    {
        _isResetMode = isReset;
        IsRegistrationMode = false;
        OnPropertyChanged(nameof(IsResetMode));
        OnPropertyChanged(nameof(IsLoginMode));
        Feedback = string.Empty;
    }

    private void SetRegistrationMode()
    {
        _isResetMode = false;
        IsRegistrationMode = true;
        OnPropertyChanged(nameof(IsResetMode));
        OnPropertyChanged(nameof(IsLoginMode));
        Feedback = string.Empty;
    }

    private void Login()
    {
        var result = _api is null
            ? _authentication.Login(Username, Password)
            : _api.Login(Username, Password);
        Feedback = result.Message;
        if (result.Succeeded && result.Store is not null)
        {
            _currentUsername = result.Username ?? Username;
            _currentRole = result.Role;
            if (result.RecoveryCode is not null)
            {
                _recoveryCodeIssued(result.RecoveryCode);
            }
            _authenticated(result.Store, result.OwnerName ?? Username);
        }
    }

    private void Register()
    {
        if (Password != ConfirmPassword)
        {
            Feedback = "A confirmação da senha não corresponde.";
            return;
        }

        if (string.IsNullOrWhiteSpace(BusinessType))
        {
            Feedback = "Selecione o tipo do seu negócio.";
            return;
        }

        var registration = new RegistrationRequest(
            OwnerName,
            Username,
            Password,
            StoreName,
            BusinessType,
            Document,
            Phone,
            Address);
        var result = _api is null
            ? _authentication.Register(registration)
            : _api.Register(registration);

        Feedback = result.Message;
        if (result.Succeeded && result.Store is not null)
        {
            _currentUsername = result.Username ?? Username;
            _currentRole = result.Role;
            if (result.RecoveryCode is not null)
            {
                _recoveryCodeIssued(result.RecoveryCode);
            }
            _authenticated(result.Store, result.OwnerName ?? Username);
        }
    }

    private void ResetPassword()
    {
        if (NewPassword != ConfirmResetPassword)
        {
            Feedback = "A confirmação da nova senha não corresponde.";
            return;
        }

        var resetRequest = new PasswordResetRequest(Username, RecoveryCode, NewPassword);
        var result = _api is null
            ? _authentication.ResetPassword(resetRequest)
            : _api.ResetPassword(resetRequest);
        Feedback = result.Message;
        if (result.Succeeded)
        {
            if (result.RecoveryCode is not null)
            {
                _recoveryCodeIssued(result.RecoveryCode);
            }
            NewPassword = string.Empty;
            ConfirmResetPassword = string.Empty;
            RecoveryCode = string.Empty;
            SetMode(isReset: false);
            Feedback = result.Message;
        }
    }
}
