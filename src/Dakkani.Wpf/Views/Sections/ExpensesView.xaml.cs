using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class ExpensesView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly IExpenseService _expenseService;

    public ExpensesView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _expenseService = App.Services.GetRequiredService<IExpenseService>();
    }

    public async Task LoadAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;
        var cats = await _expenseService.GetCategoriesAsync(storeId);
        CategoryCombo.ItemsSource = cats;
        if (cats.Count > 0) CategoryCombo.SelectedIndex = 0;

        var list = await _expenseService.GetExpensesAsync(storeId);
        ExpensesGrid.ItemsSource = list;
        var sym = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        TotalText.Text = $"إجمالي المصروفات: {MoneyRules.Format(list.Sum(x => x.Amount), sym)}";
    }

    private async void SaveExpense_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || CategoryCombo.SelectedValue is not Guid catId) return;
        if (!decimal.TryParse(AmountBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) || amount <= 0m) return;
        var method = (PaymentCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "Credit" ? PaymentMethod.Credit : PaymentMethod.Cash;

        var res = await _expenseService.CreateExpenseAsync(new ExpenseCreateRequest(
            _session.CurrentStoreId.Value, catId, amount, method, DescBox.Text, IdempotencyKey: Guid.NewGuid().ToString("N")));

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

    private async void AddCategory_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || string.IsNullOrWhiteSpace(NewCategoryBox.Text)) return;
        var res = await _expenseService.CreateCategoryAsync(_session.CurrentStoreId.Value, NewCategoryBox.Text);
        if (res.IsSuccess)
        {
            NewCategoryBox.Clear();
            await LoadAsync();
        }
    }
}
