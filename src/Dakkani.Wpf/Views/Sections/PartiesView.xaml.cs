using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class PartiesView : UserControl
{
    private readonly ICurrentSession _session;
    private bool _isCustomer = true;

    public PartiesView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
    }

    public async Task LoadAsync(bool isCustomer)
    {
        _isCustomer = isCustomer;
        AddButton.Content = isCustomer ? "إضافة زبون" : "إضافة مورد";
        PayButton.Content = isCustomer ? "تحصيل دين" : "سداد مستحق";
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        if (_isCustomer)
            PartiesGrid.ItemsSource = await App.Services.GetRequiredService<ICustomerService>().GetAllAsync(_session.CurrentStoreId.Value, SearchBox.Text);
        else
            PartiesGrid.ItemsSource = await App.Services.GetRequiredService<ISupplierService>().GetAllAsync(_session.CurrentStoreId.Value, SearchBox.Text);
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) await RefreshAsync();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var w = new PartyEditorWindow(_isCustomer) { Owner = Window.GetWindow(this) };
        if (w.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_isCustomer && PartiesGrid.SelectedItem is Customer c)
        {
            var w = new PartyEditorWindow(true, c.Id, c.Name, c.Phone, c.Address, c.Notes) { Owner = Window.GetWindow(this) };
            if (w.ShowDialog() == true) await RefreshAsync();
        }
        else if (!_isCustomer && PartiesGrid.SelectedItem is Supplier s)
        {
            var w = new PartyEditorWindow(false, s.Id, s.Name, s.Phone, s.Address, s.Notes) { Owner = Window.GetWindow(this) };
            if (w.ShowDialog() == true) await RefreshAsync();
        }
    }

    private async void Pay_Click(object sender, RoutedEventArgs e)
    {
        if (_isCustomer && PartiesGrid.SelectedItem is Customer c && c.CurrentBalance > 0m)
        {
            var w = new PartyPaymentWindow(true, c.Id, c.Name, c.CurrentBalance) { Owner = Window.GetWindow(this) };
            if (w.ShowDialog() == true) await RefreshAsync();
        }
        else if (!_isCustomer && PartiesGrid.SelectedItem is Supplier s && s.CurrentBalance > 0m)
        {
            var w = new PartyPaymentWindow(false, s.Id, s.Name, s.CurrentBalance) { Owner = Window.GetWindow(this) };
            if (w.ShowDialog() == true) await RefreshAsync();
        }
    }

    private void Statement_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        if (_isCustomer && PartiesGrid.SelectedItem is Customer c)
            new PartyStatementWindow(true, _session.CurrentStoreId.Value, c.Id, c.Name) { Owner = Window.GetWindow(this) }.ShowDialog();
        else if (!_isCustomer && PartiesGrid.SelectedItem is Supplier s)
            new PartyStatementWindow(false, _session.CurrentStoreId.Value, s.Id, s.Name) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
