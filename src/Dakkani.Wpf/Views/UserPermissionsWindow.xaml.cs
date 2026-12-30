using System.Windows;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Security;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class UserPermissionsWindow : Window
{
    private readonly AppUser _user;
    private readonly List<PermissionVm> _items;

    private sealed class PermissionVm
    {
        public string Key { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool IsGranted { get; set; }
    }

    public UserPermissionsWindow(AppUser user)
    {
        InitializeComponent();
        _user = user;
        TitleText.Text = $"تخصيص صلاحيات: {user.FullName} ({user.Username})";

        var grantedSet = user.Permissions.Where(p => p.IsGranted).Select(p => p.PermissionKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _items = PermissionKeys.All.Select(k => new PermissionVm
        {
            Key = k,
            DisplayName = PermissionKeys.GetArabicDisplayName(k),
            IsGranted = grantedSet.Contains(k)
        }).ToList();

        PermissionsList.ItemsSource = _items;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var keys = _items.Where(i => i.IsGranted).Select(i => i.Key).ToList();
        var res = await App.Services.GetRequiredService<IUserService>().UpdateUserPermissionsAsync(_user.Id, keys);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning,
                MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            return;
        }
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
