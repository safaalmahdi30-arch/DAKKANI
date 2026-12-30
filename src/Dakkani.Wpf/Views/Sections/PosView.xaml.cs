using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Dakkani.Wpf.Printing;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views.Sections;

public partial class PosView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly IProductService _productService;
    private readonly ICustomerService _customerService;
    private readonly ISalesService _salesService;
    private readonly ObservableCollection<CartLine> _cart = new();

    private sealed class CartLine : INotifyPropertyChanged
    {
        private decimal _quantity = 1m;
        private decimal _unitPrice;
        private decimal _discountAmount;
        public Guid ProductId { get; set; }
        public Guid? UnitId { get; set; }
        public string ProductName { get; set; } = "";
        public string UnitName { get; set; } = "";
        public decimal Quantity
        {
            get => _quantity;
            set { _quantity = value; Changed(); }
        }
        public decimal UnitPrice
        {
            get => _unitPrice;
            set { _unitPrice = value; Changed(); }
        }
        public decimal DiscountAmount
        {
            get => _discountAmount;
            set { _discountAmount = value; Changed(); }
        }
        public decimal LineTotal => MoneyRules.RoundAmount(_quantity * _unitPrice - _discountAmount);

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Quantity)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnitPrice)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DiscountAmount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LineTotal)));
        }
    }

    public PosView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _productService = App.Services.GetRequiredService<IProductService>();
        _customerService = App.Services.GetRequiredService<ICustomerService>();
        _salesService = App.Services.GetRequiredService<ISalesService>();

        CartGrid.ItemsSource = _cart;
        _cart.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (CartLine line in e.NewItems) line.PropertyChanged += (_, _) => RecalculateTotals();
            RecalculateTotals();
        };
    }

    public async Task LoadAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;

        ProductPicker.ItemsSource = await _productService.GetProductsAsync(new ProductFilter(storeId));
        var customers = new List<Customer> { new() { Id = Guid.Empty, Name = "زبون نقدي" } };
        customers.AddRange(await _customerService.GetAllAsync(storeId));
        CustomerCombo.ItemsSource = customers;
        CustomerCombo.SelectedIndex = 0;

        await RefreshHistoryAsync();
        RecalculateTotals();
    }

    private async Task RefreshHistoryAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        InvoicesGrid.ItemsSource = await _salesService.GetInvoicesAsync(_session.CurrentStoreId.Value);
    }

    private async void BarcodeSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !_session.CurrentStoreId.HasValue) return;
        var term = BarcodeSearchBox.Text.Trim();
        if (string.IsNullOrEmpty(term)) return;

        var product = await _productService.FindByBarcodeOrCodeAsync(_session.CurrentStoreId.Value, term);
        if (product is null)
        {
            ShowStatus($"لم يتم العثور على صنف بالكود أو الباركود: {term}", false);
            return;
        }

        AddProductToCart(product.Id, product.Name, product.BaseUnitId, product.BaseUnit?.Name ?? "-", product.SalePrice);
        BarcodeSearchBox.Clear();
    }

    private void AddSelectedProduct_Click(object sender, RoutedEventArgs e)
    {
        if (ProductPicker.SelectedItem is not ProductListItem item) return;
        AddProductToCart(item.Id, item.Name, item.BaseUnitId, item.BaseUnitName, item.SalePrice);
    }

    private void AddProductToCart(Guid productId, string name, Guid unitId, string unitName, decimal salePrice)
    {
        var existing = _cart.FirstOrDefault(c => c.ProductId == productId && c.UnitId == unitId);
        if (existing is not null)
        {
            existing.Quantity += 1m;
        }
        else
        {
            _cart.Add(new CartLine
            {
                ProductId = productId,
                UnitId = unitId,
                ProductName = name,
                UnitName = unitName,
                Quantity = 1m,
                UnitPrice = salePrice
            });
        }
        StatusText.Visibility = Visibility.Collapsed;
    }

    private void RemoveCartLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CartLine line }) _cart.Remove(line);
    }

    private void ClearCart_Click(object sender, RoutedEventArgs e)
    {
        _cart.Clear();
        InvoiceDiscountBox.Text = "0";
        PaidAmountBox.Text = "0";
    }

    private void PaymentMethod_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var tag = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        PaidAmountPanel.Visibility = tag == "Partial" ? Visibility.Visible : Visibility.Collapsed;
        RecalculateTotals();
    }

    private void TotalsInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) RecalculateTotals();
    }

    private void RecalculateTotals()
    {
        var sym = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        var subtotal = _cart.Sum(c => c.LineTotal);
        decimal.TryParse(InvoiceDiscountBox?.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var discount);
        var net = Math.Max(0m, MoneyRules.RoundAmount(subtotal - discount));

        var tag = (PaymentMethodCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        decimal paid = tag switch
        {
            "Cash" => net,
            "Credit" => 0m,
            _ => decimal.TryParse(PaidAmountBox?.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? p : 0m
        };
        var rem = Math.Max(0m, MoneyRules.RoundAmount(net - paid));

        if (SubtotalText is not null) SubtotalText.Text = MoneyRules.Format(subtotal, sym);
        if (NetTotalText is not null) NetTotalText.Text = MoneyRules.Format(net, sym);
        if (RemainingText is not null) RemainingText.Text = MoneyRules.Format(rem, sym);
    }

    private async void PostSale_Click(object sender, RoutedEventArgs e) => await PostCurrentSaleAsync(printThermal: false);
    private async void PostAndPrintThermal_Click(object sender, RoutedEventArgs e) => await PostCurrentSaleAsync(printThermal: true);

    private async Task PostCurrentSaleAsync(bool printThermal)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        if (!_session.HasPermission(PermissionKeys.PosSell))
        {
            ShowStatus("حسابك لا يملك صلاحية البيع.", false);
            return;
        }
        if (_cart.Count == 0)
        {
            ShowStatus("السلة فارغة — أضف صنفاً واحداً على الأقل.", false);
            return;
        }

        var tag = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Cash";
        var method = tag switch { "Credit" => PaymentMethod.Credit, "Partial" => PaymentMethod.Partial, _ => PaymentMethod.Cash };
        decimal.TryParse(InvoiceDiscountBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var invDiscount);
        decimal.TryParse(PaidAmountBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var paidInput);

        Guid? customerId = CustomerCombo.SelectedValue is Guid g && g != Guid.Empty ? g : null;
        var items = _cart.Select(c => new SaleLineInput(c.ProductId, c.UnitId, c.Quantity, c.UnitPrice, c.DiscountAmount)).ToList();

        var res = await _salesService.PostSaleAsync(new SaleCreateRequest(
            _session.CurrentStoreId.Value, customerId, method, invDiscount, paidInput, items, IdempotencyKey: Guid.NewGuid().ToString("N")));

        if (!res.IsSuccess || res.Data is null)
        {
            ShowStatus(res.ErrorMessage ?? "تعذر ترحيل الفاتورة.", false);
            return;
        }

        ShowStatus($"تم ترحيل الفاتورة رقم {res.Data.InvoiceNumber} بنجاح.", true);
        if (printThermal && _session.CurrentStore is not null)
        {
            var detail = await _salesService.GetInvoiceDetailAsync(_session.CurrentStoreId.Value, res.Data.Id);
            if (detail is not null) InvoicePrinter.PrintSaleInvoice(_session.CurrentStore, detail, thermal: true);
        }

        _cart.Clear();
        InvoiceDiscountBox.Text = "0";
        PaidAmountBox.Text = "0";
        await RefreshHistoryAsync();
    }

    private async void RefreshHistory_Click(object sender, RoutedEventArgs e) => await RefreshHistoryAsync();

    private async void PrintA4_Click(object sender, RoutedEventArgs e) => await PrintSelectedInvoiceAsync(false);
    private async void PrintThermal_Click(object sender, RoutedEventArgs e) => await PrintSelectedInvoiceAsync(true);

    private async Task PrintSelectedInvoiceAsync(bool thermal)
    {
        if (!_session.CurrentStoreId.HasValue || _session.CurrentStore is null || InvoicesGrid.SelectedItem is not SaleInvoiceListItem sel) return;
        var detail = await _salesService.GetInvoiceDetailAsync(_session.CurrentStoreId.Value, sel.Id);
        if (detail is not null) InvoicePrinter.PrintSaleInvoice(_session.CurrentStore, detail, thermal);
    }

    private async void ReturnFullCash_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || InvoicesGrid.SelectedItem is not SaleInvoiceListItem sel) return;
        if (!_session.HasPermission(PermissionKeys.PosReturn))
        {
            ShowStatus("حسابك لا يملك صلاحية تنفيذ المرتجعات.", false);
            return;
        }
        var detail = await _salesService.GetInvoiceDetailAsync(_session.CurrentStoreId.Value, sel.Id);
        if (detail is null) return;
        var returnLines = detail.Items
            .Where(i => i.BaseQuantity > i.ReturnedBaseQuantity)
            .Select(i => new SaleReturnLineInput(i.Id, (i.BaseQuantity - i.ReturnedBaseQuantity) / i.ConversionFactorToBase))
            .ToList();
        if (returnLines.Count == 0) return;

        var res = await _salesService.ReturnSaleAsync(new SaleReturnRequest(_session.CurrentStoreId.Value, detail.Id, returnLines, RefundAsCash: true, Reason: "مرتجع من سجل الفواتير"));
        ShowStatus(res.IsSuccess ? $"تم تنفيذ المرتجع {res.Data?.ReturnNumber}" : res.ErrorMessage ?? "تعذر المرتجع.", res.IsSuccess);
        await RefreshHistoryAsync();
    }

    private async void VoidInvoice_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || InvoicesGrid.SelectedItem is not SaleInvoiceListItem sel) return;
        if (!_session.HasPermission(PermissionKeys.PosVoid))
        {
            ShowStatus("حسابك لا يملك صلاحية إلغاء الفواتير.", false);
            return;
        }
        var confirm = MessageBox.Show($"هل تريد تنفيذ إلغاء عكسي محاسبي للفاتورة {sel.InvoiceNumber}؟", "تأكيد الإلغاء",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        if (confirm != MessageBoxResult.Yes) return;

        var res = await _salesService.VoidSaleAsync(_session.CurrentStoreId.Value, sel.Id, "إلغاء عكسي من المستخدم");
        ShowStatus(res.IsSuccess ? $"تم إلغاء الفاتورة {sel.InvoiceNumber} عكسياً." : res.ErrorMessage ?? "تعذر الإلغاء.", res.IsSuccess);
        await RefreshHistoryAsync();
    }

    private void ShowStatus(string message, bool isSuccess)
    {
        StatusText.Text = message;
        StatusText.Foreground = (System.Windows.Media.Brush)FindResource(isSuccess ? "BrushSuccess" : "BrushDanger");
        StatusText.Visibility = Visibility.Visible;
    }
}
