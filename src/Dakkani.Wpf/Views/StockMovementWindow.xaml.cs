using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class StockMovementWindow : Window
{
    private readonly bool _isInbound;
    private readonly IProductService _productService;
    private readonly IInventoryService _inventoryService;
    private readonly ICurrentSession _session;

    private sealed record UnitOption(Guid UnitId, string Label);

    public StockMovementWindow(bool isInbound)
    {
        InitializeComponent();
        _isInbound = isInbound;
        _productService = App.Services.GetRequiredService<IProductService>();
        _inventoryService = App.Services.GetRequiredService<IInventoryService>();
        _session = App.Services.GetRequiredService<ICurrentSession>();

        TitleText.Text = isInbound ? "إدخال مخزون (دخول)" : "إخراج مخزون / تالف / تسوية نقص";
        UnitCostPanel.Visibility = isInbound ? Visibility.Visible : Visibility.Collapsed;

        MovementTypeCombo.ItemsSource = isInbound
            ? new[]
            {
                new { Value = StockMovementType.ManualIn, Label = "إدخال يدوي" },
                new { Value = StockMovementType.OpeningBalance, Label = "رصيد افتتاحي" },
                new { Value = StockMovementType.AdjustmentIn, Label = "تسوية زيادة" }
            }
            : new[]
            {
                new { Value = StockMovementType.ManualOut, Label = "إخراج يدوي" },
                new { Value = StockMovementType.DamagedOrLost, Label = "تالف / مفقود" },
                new { Value = StockMovementType.AdjustmentOut, Label = "تسوية نقص" }
            };
        MovementTypeCombo.DisplayMemberPath = "Label";
        MovementTypeCombo.SelectedValuePath = "Value";
        MovementTypeCombo.SelectedIndex = 0;

        Loaded += StockMovementWindow_Loaded;
    }

    private async void StockMovementWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var products = await _productService.GetProductsAsync(new ProductFilter(_session.CurrentStoreId.Value));
        ProductCombo.ItemsSource = products;
        if (products.Count > 0) ProductCombo.SelectedIndex = 0;
    }

    private async void ProductCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || ProductCombo.SelectedValue is not Guid productId) return;
        var p = await _productService.GetByIdAsync(_session.CurrentStoreId.Value, productId);
        if (p is null) return;

        var options = new List<UnitOption>
        {
            new(p.BaseUnitId, $"{p.BaseUnit?.Name ?? "أساسية"} (أساسية — ×1)")
        };
        foreach (var u in p.AdditionalUnits)
        {
            options.Add(new(u.UnitId, $"{u.Unit?.Name ?? "إضافية"} (×{u.ConversionFactorToBase:0.####})"));
        }

        UnitCombo.ItemsSource = options;
        UnitCombo.SelectedIndex = 0;
        UnitCostBox.Text = p.AverageCost.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue || ProductCombo.SelectedValue is not Guid productId)
        {
            ShowError("يرجى اختيار الصنف.");
            return;
        }
        if (!decimal.TryParse(QtyBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) || qty <= 0m)
        {
            ShowError("يرجى إدخال كمية صحيحة أكبر من صفر.");
            return;
        }

        var unitId = UnitCombo.SelectedValue as Guid?;
        var movementType = (StockMovementType)MovementTypeCombo.SelectedValue;

        SaveButton.IsEnabled = false;
        try
        {
            if (_isInbound)
            {
                if (!decimal.TryParse(UnitCostBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var unitCost) || unitCost < 0m)
                {
                    ShowError("يرجى إدخال تكلفة وحدة صحيحة.");
                    return;
                }

                var res = await _inventoryService.RecordStockInAsync(new StockInRequest(
                    _session.CurrentStoreId.Value, productId, unitId, qty, unitCost, movementType, ReasonBox.Text, RefBox.Text));
                if (!res.IsSuccess) { ShowError(res.ErrorMessage); return; }
            }
            else
            {
                var res = await _inventoryService.RecordStockOutAsync(new StockOutRequest(
                    _session.CurrentStoreId.Value, productId, unitId, qty, movementType, ReasonBox.Text, RefBox.Text));
                if (!res.IsSuccess) { ShowError(res.ErrorMessage); return; }
            }

            DialogResult = true;
            Close();
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? "حدث خطأ.";
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
