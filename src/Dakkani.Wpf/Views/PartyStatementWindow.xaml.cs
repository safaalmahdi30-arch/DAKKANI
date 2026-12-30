using System.Windows;
using Dakkani.Application.Abstractions;
using Dakkani.Wpf.Printing;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class PartyStatementWindow : Window
{
    private readonly bool _isCustomer;
    private readonly Guid _storeId;
    private readonly Guid _partyId;
    private readonly string _partyName;
    private IReadOnlyList<PartyStatementItem> _items = [];

    public PartyStatementWindow(bool isCustomer, Guid storeId, Guid partyId, string partyName)
    {
        InitializeComponent();
        _isCustomer = isCustomer;
        _storeId = storeId;
        _partyId = partyId;
        _partyName = partyName;
        TitleText.Text = $"كشف حساب {(isCustomer ? "الزبون" : "المورد")}: {partyName}";
        Loaded += PartyStatementWindow_Loaded;
    }

    private async void PartyStatementWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _items = _isCustomer
            ? await App.Services.GetRequiredService<ICustomerService>().GetStatementAsync(_storeId, _partyId)
            : await App.Services.GetRequiredService<ISupplierService>().GetStatementAsync(_storeId, _partyId);
        StatementGrid.ItemsSource = _items;
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var rows = _items.Select(i => (IReadOnlyList<string>)[
            i.DateUtc.ToString("yyyy-MM-dd HH:mm"), i.TransactionTypeArabic, i.ReferenceNumber ?? "-",
            i.Description, i.Debit.ToString("N2"), i.Credit.ToString("N2"), i.BalanceAfter.ToString("N2")
        ]).ToList();
        InvoicePrinter.PrintTable(TitleText.Text, $"تاريخ الطباعة: {DateTime.Now:yyyy-MM-dd HH:mm}",
            ["التاريخ", "النوع", "المرجع", "البيان", "مدين", "دائن", "الرصيد"], rows);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
