using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class ProductEditorWindow : Window
{
    private readonly IProductService _productService;
    private readonly ICategoryService _categoryService;
    private readonly IUnitService _unitService;
    private readonly ICurrentSession _session;
    private readonly Guid? _editingProductId;

    private IReadOnlyList<UnitOfMeasure> _allUnits = [];
    private readonly ObservableCollection<UnitRowVm> _unitRows = new();
    private readonly ObservableCollection<VariantRowVm> _variantRows = new();

    private sealed class UnitRowVm
    {
        public Guid UnitId { get; set; }
        public string UnitName { get; set; } = "";
        public decimal ConversionFactorToBase { get; set; }
        public string? Barcode { get; set; }
        public decimal? SalePrice { get; set; }
    }

    private sealed class VariantRowVm
    {
        public string VariantName { get; set; } = "";
        public string? Color { get; set; }
        public string? Size { get; set; }
        public string? Barcode { get; set; }
    }

    public ProductEditorWindow(Guid? productId = null)
    {
        InitializeComponent();
        _productService = App.Services.GetRequiredService<IProductService>();
        _categoryService = App.Services.GetRequiredService<ICategoryService>();
        _unitService = App.Services.GetRequiredService<IUnitService>();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _editingProductId = productId;

        UnitsGrid.ItemsSource = _unitRows;
        VariantsGrid.ItemsSource = _variantRows;

        Loaded += ProductEditorWindow_Loaded;
    }

    private async void ProductEditorWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;

        var categories = await _categoryService.GetAllAsync(storeId);
        CategoryCombo.ItemsSource = categories;

        _allUnits = await _unitService.GetAllAsync(storeId);
        BaseUnitCombo.ItemsSource = _allUnits;
        AddUnitCombo.ItemsSource = _allUnits;
        if (_allUnits.Count > 0)
        {
            BaseUnitCombo.SelectedIndex = 0;
            AddUnitCombo.SelectedIndex = Math.Min(1, _allUnits.Count - 1);
        }

        if (_editingProductId.HasValue)
        {
            HeaderTitle.Text = "تعديل بيانات الصنف";
            OpeningQtyPanel.Visibility = Visibility.Collapsed;
            EditQtyNotice.Visibility = Visibility.Visible;
            PriceReasonPanel.Visibility = Visibility.Visible;

            var p = await _productService.GetByIdAsync(storeId, _editingProductId.Value);
            if (p is not null)
            {
                NameBox.Text = p.Name;
                CodeBox.Text = p.Code;
                BarcodeBox.Text = p.Barcode;
                CategoryCombo.SelectedValue = p.CategoryId;
                BaseUnitCombo.SelectedValue = p.BaseUnitId;
                PurchasePriceBox.Text = p.PurchasePrice.ToString("0.####", CultureInfo.InvariantCulture);
                SalePriceBox.Text = p.SalePrice.ToString("0.##", CultureInfo.InvariantCulture);
                MinStockBox.Text = p.MinimumStock.ToString("0.####", CultureInfo.InvariantCulture);
                NotesBox.Text = p.Notes;

                foreach (var u in p.AdditionalUnits)
                {
                    _unitRows.Add(new UnitRowVm
                    {
                        UnitId = u.UnitId,
                        UnitName = u.Unit?.Name ?? _allUnits.FirstOrDefault(x => x.Id == u.UnitId)?.Name ?? "-",
                        ConversionFactorToBase = u.ConversionFactorToBase,
                        Barcode = u.Barcode,
                        SalePrice = u.SalePrice
                    });
                }

                foreach (var v in p.Variants)
                {
                    _variantRows.Add(new VariantRowVm
                    {
                        VariantName = v.VariantName,
                        Color = v.Color,
                        Size = v.Size,
                        Barcode = v.Barcode
                    });
                }
            }
        }
        NameBox.Focus();
    }

    private void AddUnitRow_Click(object sender, RoutedEventArgs e)
    {
        if (AddUnitCombo.SelectedItem is not UnitOfMeasure unit) return;
        if (!decimal.TryParse(AddUnitFactorBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var factor) || factor <= 0m)
        {
            ShowError("معامل التحويل يجب أن يكون رقماً أكبر من صفر.");
            return;
        }
        decimal? salePrice = null;
        if (!string.IsNullOrWhiteSpace(AddUnitSalePriceBox.Text) &&
            decimal.TryParse(AddUnitSalePriceBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var sp))
        {
            salePrice = sp;
        }

        _unitRows.Add(new UnitRowVm
        {
            UnitId = unit.Id,
            UnitName = unit.Name,
            ConversionFactorToBase = factor,
            Barcode = string.IsNullOrWhiteSpace(AddUnitBarcodeBox.Text) ? null : AddUnitBarcodeBox.Text.Trim(),
            SalePrice = salePrice
        });
        AddUnitBarcodeBox.Clear();
        AddUnitSalePriceBox.Clear();
    }

    private void RemoveUnitRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: UnitRowVm row })
            _unitRows.Remove(row);
    }

    private void AddVariantRow_Click(object sender, RoutedEventArgs e)
    {
        var name = VarNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            var parts = new[] { VarColorBox.Text.Trim(), VarSizeBox.Text.Trim() }.Where(s => s.Length > 0);
            name = string.Join(" - ", parts);
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("يرجى إدخال اسم المتغير أو اللون/المقاس.");
            return;
        }

        _variantRows.Add(new VariantRowVm
        {
            VariantName = name,
            Color = string.IsNullOrWhiteSpace(VarColorBox.Text) ? null : VarColorBox.Text.Trim(),
            Size = string.IsNullOrWhiteSpace(VarSizeBox.Text) ? null : VarSizeBox.Text.Trim(),
            Barcode = string.IsNullOrWhiteSpace(VarBarcodeBox.Text) ? null : VarBarcodeBox.Text.Trim()
        });
        VarNameBox.Clear();
        VarColorBox.Clear();
        VarSizeBox.Clear();
        VarBarcodeBox.Clear();
    }

    private void RemoveVariantRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: VariantRowVm row })
            _variantRows.Remove(row);
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue) return;
        if (BaseUnitCombo.SelectedValue is not Guid baseUnitId)
        {
            ShowError("يرجى اختيار الوحدة الأساسية.");
            return;
        }

        if (!decimal.TryParse(PurchasePriceBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var purchasePrice) ||
            !decimal.TryParse(SalePriceBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var salePrice) ||
            !decimal.TryParse(MinStockBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var minStock))
        {
            ShowError("يرجى إدخال أرقام صحيحة للأسعار والحد الأدنى.");
            return;
        }

        var unitInputs = _unitRows
            .Select(u => new ProductUnitInput(u.UnitId, u.ConversionFactorToBase, u.Barcode, SalePrice: u.SalePrice))
            .ToList();

        var variantInputs = _variantRows
            .Select(v => new ProductVariantInput(v.VariantName, v.Color, v.Size, Barcode: v.Barcode))
            .ToList();

        SaveButton.IsEnabled = false;
        try
        {
            if (_editingProductId.HasValue)
            {
                var res = await _productService.UpdateAsync(new ProductUpdateRequest(
                    ProductId: _editingProductId.Value,
                    StoreId: _session.CurrentStoreId.Value,
                    Name: NameBox.Text,
                    Code: CodeBox.Text,
                    Barcode: BarcodeBox.Text,
                    CategoryId: CategoryCombo.SelectedValue as Guid?,
                    BaseUnitId: baseUnitId,
                    PurchasePrice: purchasePrice,
                    SalePrice: salePrice,
                    MinimumStock: minStock,
                    Notes: NotesBox.Text,
                    HasVariants: variantInputs.Count > 0,
                    PriceChangeReason: PriceReasonBox.Text,
                    AdditionalUnits: unitInputs,
                    Variants: variantInputs));

                if (!res.IsSuccess) { ShowError(res.ErrorMessage); return; }
            }
            else
            {
                decimal.TryParse(OpeningQtyBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var openingQty);
                var res = await _productService.CreateAsync(new ProductCreateRequest(
                    StoreId: _session.CurrentStoreId.Value,
                    Name: NameBox.Text,
                    Code: CodeBox.Text,
                    Barcode: BarcodeBox.Text,
                    CategoryId: CategoryCombo.SelectedValue as Guid?,
                    BaseUnitId: baseUnitId,
                    PurchasePrice: purchasePrice,
                    SalePrice: salePrice,
                    MinimumStock: minStock,
                    OpeningQuantity: openingQty,
                    Notes: NotesBox.Text,
                    HasVariants: variantInputs.Count > 0,
                    AdditionalUnits: unitInputs,
                    Variants: variantInputs));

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
        ErrorText.Text = message ?? "حدث خطأ غير معروف.";
        ErrorText.Visibility = Visibility.Visible;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
