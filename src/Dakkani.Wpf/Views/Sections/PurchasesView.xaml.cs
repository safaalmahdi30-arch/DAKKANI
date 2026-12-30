using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class PurchasesView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly IProductService _productService;
    private readonly ISupplierService _supplierService;
    private readonly IPurchaseService _purchaseService;
    private readonly ObservableCollection<PurchaseLineVm> _lines = new();

    private sealed class PurchaseLineVm
    {
        public Guid ProductId { get; set; }
        public Guid? UnitId { get; set; }
        public string ProductName { get; set; } = "";
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal LineTotal => MoneyRules.RoundAmount(Quantity * UnitPrice);
    }

    public PurchasesView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _productService = App.Services.GetRequiredService<IProductService>();
        _supplierService = App.Services.GetRequiredService<ISupplierService>();
        _purchaseService = App.Services.GetRequiredService<IPurchaseService>();
        LinesGrid.ItemsSource = _lines;
        _lines.CollectionChanged += (_, _) => UpdateTotal();
    }

    public async Task LoadAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;
        ProductCombo.ItemsSource = await _productService.GetProductsAsync(new ProductFilter(storeId));
        var suppliers = new List<Supplier> { new() { Id = Guid.Empty, Name = "مورد نقدي" } };
        suppliers.AddRange(await _supplierService.GetAllAsync(storeId));
        SupplierCombo.ItemsSource = suppliers;
        SupplierCombo.SelectedIndex = 0;
        await RefreshHistoryAsync();
    }

    private void ProductCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProductCombo.SelectedItem is ProductListItem item)
            CostBox.Text = item.PurchasePrice.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        if (ProductCombo.SelectedItem is not ProductListItem item) return;
        if (!decimal.TryParse(QtyBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) || qty <= 0m) return;
        if (!decimal.TryParse(CostBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var cost) || cost < 0m) return;

        _lines.Add(new PurchaseLineVm { ProductId = item.Id, UnitId = item.BaseUnitId, ProductName = item.Name, Quantity = qty, UnitPrice = cost });
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PurchaseLineVm vm }) _lines.Remove(vm);
    }

    private void PaymentCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var tag = (PaymentCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        PaidPanel.Visibility = tag == "Partial" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTotal()
    {
        var sym = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        TotalText.Text = MoneyRules.Format(_lines.Sum(x => x.LineTotal), sym);
    }

    private async void PostPurchase_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || _lines.Count == 0) return;
        var tag = (PaymentCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        var method = tag switch { "Credit" => PaymentMethod.Credit, "Partial" => PaymentMethod.Partial, _ => PaymentMethod.Cash };
        decimal.TryParse(PaidBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var paid);
        Guid? supplierId = SupplierCombo.SelectedValue is Guid g && g != Guid.Empty ? g : null;

        var res = await _purchaseService.PostPurchaseAsync(new PurchaseCreateRequest(
            _session.CurrentStoreId.Value, supplierId, SupInvNoBox.Text, method, 0m, paid,
            _lines.Select(l => new PurchaseLineInput(l.ProductId, l.UnitId, l.Quantity, l.UnitPrice)).ToList(),
            IdempotencyKey: Guid.NewGuid().ToString("N")));

        StatusText.Text = res.IsSuccess ? $"تم ترحيل فاتورة الشراء {res.Data?.InvoiceNumber} وتحديث المخزون والمتوسط المرجح." : res.ErrorMessage;
        StatusText.Foreground = (System.Windows.Media.Brush)FindResource(res.IsSuccess ? "BrushSuccess" : "BrushDanger");
        StatusText.Visibility = Visibility.Visible;

        if (res.IsSuccess)
        {
            _lines.Clear();
            SupInvNoBox.Clear();
            await RefreshHistoryAsync();
        }
    }

    private async void RefreshHistory_Click(object sender, RoutedEventArgs e) => await RefreshHistoryAsync();
    private async Task RefreshHistoryAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        HistoryGrid.ItemsSource = await _purchaseService.GetInvoicesAsync(_session.CurrentStoreId.Value);
    }

    private async void ReturnPurchase_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || HistoryGrid.SelectedItem is not PurchaseInvoiceListItem sel) return;
        var detail = await _purchaseService.GetInvoiceDetailAsync(_session.CurrentStoreId.Value, sel.Id);
        if (detail is null) return;
        var items = detail.Items
            .Where(i => i.BaseQuantity > i.ReturnedBaseQuantity)
            .Select(i => new PurchaseReturnLineInput(i.Id, (i.BaseQuantity - i.ReturnedBaseQuantity) / i.ConversionFactorToBase))
            .ToList();
        if (items.Count == 0) return;

        var res = await _purchaseService.ReturnPurchaseAsync(new PurchaseReturnRequest(
            _session.CurrentStoreId.Value, detail.Id, items, ReceiveAsCash: !detail.SupplierId.HasValue, Reason: "مرتجع شراء"));
        MessageBox.Show(res.IsSuccess ? $"تم تنفيذ مرتجع الشراء {res.Data?.ReturnNumber}" : res.ErrorMessage, "DAKKANI | دكاني",
            MessageBoxButton.OK, res.IsSuccess ? MessageBoxImage.Information : MessageBoxImage.Warning,
            MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        await RefreshHistoryAsync();
    }
}
