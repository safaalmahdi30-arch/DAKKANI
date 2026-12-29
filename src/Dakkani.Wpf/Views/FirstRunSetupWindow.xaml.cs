using System.Windows;
using Dakkani.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class FirstRunSetupWindow : Window
{
    private readonly IAuthService _authService;

    public FirstRunSetupWindow()
    {
        InitializeComponent();
        _authService = App.Services.GetRequiredService<IAuthService>();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        SaveButton.IsEnabled = false;

        try
        {
            var request = new FirstRunSetupRequest(
                StoreName: StoreNameBox.Text,
                StorePhone: StorePhoneBox.Text,
                StoreAddress: StoreAddressBox.Text,
                AdminFullName: AdminNameBox.Text,
                AdminUsername: AdminUsernameBox.Text,
                AdminPassword: PasswordBox.Password,
                ConfirmPassword: ConfirmPasswordBox.Password,
                CurrencySymbol: string.IsNullOrWhiteSpace(CurrencyBox.Text) ? "ر.ي" : CurrencyBox.Text);

            var result = await _authService.SetupFirstRunAsync(request);
            if (!result.IsSuccess)
            {
                ErrorText.Text = result.ErrorMessage;
                ErrorText.Visibility = Visibility.Visible;
                return;
            }

            DialogResult = true;
            Close();
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
