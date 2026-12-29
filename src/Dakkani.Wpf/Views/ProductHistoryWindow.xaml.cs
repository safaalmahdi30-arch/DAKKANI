using System.Windows;
using Dakkani.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class ProductHistoryWindow : Window
{
    private readonly Guid _storeId;
    private readonly Guid _productId;
    private readonly string _productName;

    public ProductHistoryWindow(Guid storeId, Guid productId, string productName)
    {
        InitializeComponent();
        _storeId = storeId;
        _productId = productId;
        _productName = productName;
        Loaded += ProductHistoryWindow_Loaded;
    }

    private async void ProductHistoryWindow_Loaded(object sender, RoutedEventArgs e)
    {
        TitleText.Text = $"سجل الصنف: {_productName}";
        var inv = App.Services.GetRequiredService<IInventoryService>();
        var prod = App.Services.GetRequiredService<IProductService>();

        MovementsGrid.ItemsSource = await inv.GetMovementsAsync(new StockMovementFilter(_storeId, ProductId: _productId));
        PriceHistoryGrid.ItemsSource = await prod.GetPriceHistoryAsync(_storeId, _productId);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
