using System.Windows;
using System.Windows.Input;
using Dakkani.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class LoginWindow : Window
{
    private readonly IAuthService _authService;
    private readonly IStoreService _storeService;
    private readonly ILocalPreferencesService _preferences;

    public LoginWindow()
    {
        InitializeComponent();
        _authService = App.Services.GetRequiredService<IAuthService>();
        _storeService = App.Services.GetRequiredService<IStoreService>();
        _preferences = App.Services.GetRequiredService<ILocalPreferencesService>();
        Loaded += LoginWindow_Loaded;
    }

    private async void LoginWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var stores = await _storeService.GetActiveStoresAsync();
        StoreCombo.ItemsSource = stores;

        var prefs = await _preferences.LoadAsync();
        if (prefs.LastStoreId.HasValue && stores.Any(s => s.Id == prefs.LastStoreId.Value))
        {
            StoreCombo.SelectedValue = prefs.LastStoreId.Value;
        }
        else if (stores.Count > 0)
        {
            StoreCombo.SelectedIndex = 0;
        }

        if (prefs.RememberUsername && !string.IsNullOrWhiteSpace(prefs.RememberedUsername))
        {
            UsernameBox.Text = prefs.RememberedUsername;
            RememberCheck.IsChecked = true;
            PasswordBox.Focus();
        }
        else
        {
            UsernameBox.Focus();
        }
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e) => await PerformLoginAsync();

    private async void PasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await PerformLoginAsync();
        }
    }

    private async Task PerformLoginAsync()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (StoreCombo.SelectedValue is not Guid storeId)
        {
            ErrorText.Text = "يرجى اختيار المحل أولاً.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            var result = await _authService.LoginAsync(new LoginRequest(
                storeId,
                UsernameBox.Text,
                PasswordBox.Password,
                RememberCheck.IsChecked == true));

            if (!result.IsSuccess)
            {
                ErrorText.Text = result.ErrorMessage;
                ErrorText.Visibility = Visibility.Visible;
                PasswordBox.Clear();
                PasswordBox.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
