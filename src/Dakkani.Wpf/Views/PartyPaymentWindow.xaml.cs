using System.Globalization;
using System.Windows;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class PartyPaymentWindow : Window
{
    private readonly bool _isCustomer;
    private readonly Guid _partyId;
    private readonly ICurrentSession _session;

    public PartyPaymentWindow(bool isCustomer, Guid partyId, string partyName, decimal currentBalance)
    {
        InitializeComponent();
        _isCustomer = isCustomer;
        _partyId = partyId;
        _session = App.Services.GetRequiredService<ICurrentSession>();

        TitleText.Text = isCustomer ? $"تحصيل دين: {partyName}" : $"سداد للمورد: {partyName}";
        BalanceText.Text = $"الرصيد المستحق الحالي: {MoneyRules.Format(currentBalance)}";
        AmountBox.Text = currentBalance.ToString("0.##", CultureInfo.InvariantCulture);
        Loaded += (_, _) => { AmountBox.Focus(); AmountBox.SelectAll(); };
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue) return;
        if (!decimal.TryParse(AmountBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) || amount <= 0m)
        {
            ErrorText.Text = "يرجى إدخال مبلغ صحيح أكبر من صفر.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var req = new PartyPaymentRequest(_session.CurrentStoreId.Value, _partyId, amount, Notes: NotesBox.Text, IdempotencyKey: Guid.NewGuid().ToString("N"));
            var res = _isCustomer
                ? await App.Services.GetRequiredService<ICustomerService>().CollectDebtAsync(req)
                : await App.Services.GetRequiredService<ISupplierService>().PaySupplierAsync(req);

            if (!res.IsSuccess)
            {
                ErrorText.Text = res.ErrorMessage;
                ErrorText.Visibility = Visibility.Visible;
                return;
            }
            DialogResult = true;
            Close();
        }
        finally { SaveButton.IsEnabled = true; }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
