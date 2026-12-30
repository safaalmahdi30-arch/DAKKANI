using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class CashboxView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly ICashboxService _cashboxService;

    public CashboxView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _cashboxService = App.Services.GetRequiredService<ICashboxService>();
    }

    public async Task LoadAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var sym = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        var sum = await _cashboxService.GetSummaryAsync(_session.CurrentStoreId.Value);

        OpeningText.Text = MoneyRules.Format(sum.OpeningBalance, sym);
        ReceiptsText.Text = MoneyRules.Format(sum.TotalReceipts, sym);
        PaymentsText.Text = MoneyRules.Format(sum.TotalPayments, sym);
        BalanceText.Text = MoneyRules.Format(sum.CurrentBalance, sym);
        ActualCashBox.Text = sum.CurrentBalance.ToString("0.##", CultureInfo.InvariantCulture);

        TxGrid.ItemsSource = sum.RecentTransactions;
        CloseGrid.ItemsSource = await _cashboxService.GetDailyClosesAsync(_session.CurrentStoreId.Value);
    }

    private async void RecordEntry_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        if (!decimal.TryParse(AmountBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) || amount <= 0m) return;
        var tag = (EntryTypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "CapitalDeposit";
        var type = Enum.Parse<CashTransactionType>(tag);

        var res = await _cashboxService.RecordManualEntryAsync(new CashboxManualEntryRequest(
            _session.CurrentStoreId.Value, null, type, amount, DescBox.Text, IdempotencyKey: Guid.NewGuid().ToString("N")));

        if (!res.IsSuccess)
            MessageBox.Show(res.ErrorMessage, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning,
                MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        else
        {
            AmountBox.Clear();
            DescBox.Clear();
            await LoadAsync();
        }
    }

    private async void CloseDay_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        if (!decimal.TryParse(ActualCashBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var actual) || actual < 0m) return;

        var res = await _cashboxService.CloseDayAsync(new DailyCloseRequest(_session.CurrentStoreId.Value, null, actual, CloseNotesBox.Text));
        if (!res.IsSuccess)
            MessageBox.Show(res.ErrorMessage, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning,
                MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        else
        {
            MessageBox.Show($"تم إقفال اليوم بنجاح.\nالفرق المسجل: {MoneyRules.Format(res.Data!.VarianceAmount)}", "إقفال الصندوق",
                MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            CloseNotesBox.Clear();
            await LoadAsync();
        }
    }
}
