using System.Windows;
using Dakkani.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class ChangePasswordWindow : Window
{
    private readonly IAuthService _authService;

    public ChangePasswordWindow()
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
            var result = await _authService.ChangePasswordAsync(
                new ChangePasswordRequest(CurrentBox.Password, NewBox.Password, ConfirmBox.Password));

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
