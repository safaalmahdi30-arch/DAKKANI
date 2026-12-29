using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace Dakkani.Wpf.Views;

public partial class StockCountWindow : Window
{
    private readonly Guid _storeId;
    private readonly Guid _sessionId;
    private readonly IInventoryService _inventoryService;
    private readonly ObservableCollection<CountLineVm> _rows = new();

    private sealed class CountLineVm : INotifyPropertyChanged
    {
        private decimal _actualQuantity;
        public Guid ProductId { get; set; }
        public string ProductCode { get; set; } = "";
        public string ProductName { get; set; } = "";
        public decimal SystemQuantity { get; set; }
        public decimal ActualQuantity
        {
            get => _actualQuantity;
            set
            {
                _actualQuantity = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActualQuantity)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Difference)));
            }
        }
        public decimal Difference => ActualQuantity - SystemQuantity;
        public string? Notes { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public StockCountWindow(Guid storeId, Guid sessionId)
    {
        InitializeComponent();
        _storeId = storeId;
        _sessionId = sessionId;
        _inventoryService = App.Services.GetRequiredService<IInventoryService>();
        LinesGrid.ItemsSource = _rows;
        Loaded += StockCountWindow_Loaded;
    }

    private async void StockCountWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var session = await _inventoryService.GetStockCountSessionAsync(_storeId, _sessionId);
        if (session is null) { Close(); return; }

        TitleText.Text = $"جلسة جرد فعلي — {session.SessionNumber}";
        var isOpen = session.Status == StockCountStatus.Open;
        StatusText.Text = isOpen ? "الحالة: مفتوحة — أدخل الكميات الفعلية ثم اعتمد الجرد." : "الحالة: معتمدة ومغلقة.";
        LinesGrid.IsReadOnly = !isOpen;
        SaveDraftButton.IsEnabled = isOpen;
        CompleteButton.IsEnabled = isOpen;

        _rows.Clear();
        foreach (var l in session.Lines.OrderBy(x => x.Product?.Name))
        {
            _rows.Add(new CountLineVm
            {
                ProductId = l.ProductId,
                ProductCode = l.Product?.Code ?? "-",
                ProductName = l.Product?.Name ?? "-",
                SystemQuantity = l.SystemQuantity,
                ActualQuantity = l.ActualQuantity,
                Notes = l.Notes
            });
        }
    }

    private async Task<bool> SaveLinesInternalAsync()
    {
        var inputs = _rows.Select(r => new StockCountLineInput(r.ProductId, r.ActualQuantity, r.Notes)).ToList();
        var res = await _inventoryService.SaveStockCountLinesAsync(_storeId, _sessionId, inputs);
        if (!res.IsSuccess)
        {
            MessageText.Text = res.ErrorMessage;
            MessageText.Foreground = (System.Windows.Media.Brush)FindResource("BrushDanger");
            return false;
        }
        return true;
    }

    private async void SaveDraft_Click(object sender, RoutedEventArgs e)
    {
        if (await SaveLinesInternalAsync())
        {
            MessageText.Text = "تم حفظ مسودة الجرد.";
            MessageText.Foreground = (System.Windows.Media.Brush)FindResource("BrushSuccess");
        }
    }

    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (!await SaveLinesInternalAsync()) return;

        var confirm = MessageBox.Show(
            "سيتم اعتماد الجرد وتحديث أرصدة الأصناف وتسجيل حركات تسوية موثقة لكل فرق. هل تريد المتابعة؟",
            "تأكيد اعتماد الجرد",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        if (confirm != MessageBoxResult.Yes) return;

        var res = await _inventoryService.CompleteStockCountAsync(_storeId, _sessionId);
        if (!res.IsSuccess)
        {
            MessageText.Text = res.ErrorMessage;
            MessageText.Foreground = (System.Windows.Media.Brush)FindResource("BrushDanger");
            return;
        }

        DialogResult = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
