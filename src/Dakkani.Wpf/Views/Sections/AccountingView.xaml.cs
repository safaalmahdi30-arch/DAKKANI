using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class AccountingView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly IAccountingService _accountingService;

    public AccountingView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _accountingService = App.Services.GetRequiredService<IAccountingService>();
        FromDate.SelectedDate = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        ToDate.SelectedDate = DateTime.Now.Date;
    }

    public async Task LoadAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;
        var sym = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;

        var fromUtc = (FromDate.SelectedDate ?? DateTime.Now.Date).Date.ToUniversalTime();
        var toUtc = (ToDate.SelectedDate ?? DateTime.Now.Date).Date.AddDays(1).ToUniversalTime();

        var pl = await _accountingService.GetProfitAndLossAsync(storeId, fromUtc, toUtc);
        NetSalesText.Text = MoneyRules.Format(pl.NetSales, sym);
        CogsText.Text = MoneyRules.Format(pl.CostOfGoodsSold, sym);
        GrossProfitText.Text = MoneyRules.Format(pl.GrossProfit, sym);
        OpExText.Text = MoneyRules.Format(pl.OperatingExpenses, sym);
        NetProfitText.Text = MoneyRules.Format(pl.NetProfit, sym);
        CashBalanceText.Text = MoneyRules.Format(pl.CashboxBalance, sym);

        var trial = await _accountingService.GetTrialBalanceAsync(storeId);
        TrialGrid.ItemsSource = trial;
        var deb = trial.Sum(x => x.TotalDebit);
        var crd = trial.Sum(x => x.TotalCredit);
        BalanceCheckText.Text = deb == crd
            ? $"ميزان المراجعة متوازن تماماً — إجمالي المدين: {MoneyRules.Format(deb, sym)} | إجمالي الدائن: {MoneyRules.Format(crd, sym)}"
            : $"تحذير: فرق في التوازن — المدين: {deb:N2} | الدائن: {crd:N2}";
        BalanceCheckText.Foreground = (System.Windows.Media.Brush)FindResource(deb == crd ? "BrushSuccess" : "BrushDanger");

        JournalGrid.ItemsSource = await _accountingService.GetJournalEntriesAsync(storeId);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
}
