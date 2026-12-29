using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class AddUserWindow : Window
{
    private readonly IUserService _userService;
    private readonly ICurrentSession _session;

    public AddUserWindow()
    {
        InitializeComponent();
        _userService = App.Services.GetRequiredService<IUserService>();
        _session = App.Services.GetRequiredService<ICurrentSession>();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue)
        {
            ErrorText.Text = "لم يتم تحديد المحل النشط.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        var tag = (RoleCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cashier";
        var role = Enum.TryParse<UserRole>(tag, out var parsed) ? parsed : UserRole.Cashier;

        SaveButton.IsEnabled = false;
        try
        {
            var result = await _userService.CreateUserAsync(
                _session.CurrentStoreId.Value,
                FullNameBox.Text,
                UsernameBox.Text,
                PasswordBox.Password,
                role,
                PhoneBox.Text);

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
