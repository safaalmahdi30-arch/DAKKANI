using System.Data;
using System.Windows;
using System.Windows.Controls;
using Dakkani.Application.Abstractions;
using Dakkani.Wpf.Printing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace Dakkani.Wpf.Views.Sections;

public partial class ReportsView : UserControl
{
    private readonly ICurrentSession _session;
    private readonly IReportingService _reportingService;
    private ReportTableResult? _currentReport;

    private sealed record ReportOption(ReportKind Kind, string Label);

    public ReportsView()
    {
        InitializeComponent();
        _session = App.Services.GetRequiredService<ICurrentSession>();
        _reportingService = App.Services.GetRequiredService<IReportingService>();

        ReportCombo.ItemsSource = new List<ReportOption>
        {
            new(ReportKind.DailySales, "1. المبيعات اليومية"),
            new(ReportKind.WeeklySales, "2. المبيعات الأسبوعية"),
            new(ReportKind.MonthlySales, "3. المبيعات الشهرية"),
            new(ReportKind.YearlySales, "4. المبيعات السنوية"),
            new(ReportKind.ProfitAndLoss, "5. الأرباح والخسائر"),
            new(ReportKind.CashVsCreditSales, "6. المبيعات النقدية والآجلة"),
            new(ReportKind.Purchases, "7. المشتريات"),
            new(ReportKind.Expenses, "8. المصروفات"),
            new(ReportKind.CashboxMovements, "9. حركة الصندوق"),
            new(ReportKind.InventoryAndCount, "10. المخزون والجرد"),
            new(ReportKind.CustomerDebts, "11. ديون الزبائن"),
            new(ReportKind.SupplierPayables, "12. مستحقات الموردين"),
            new(ReportKind.TopSellingProducts, "13. الأصناف الأكثر مبيعاً"),
            new(ReportKind.StagnantProducts, "14. الأصناف الراكدة"),
            new(ReportKind.Returns, "15. المرتجعات")
        };
        ReportCombo.SelectedIndex = 0;
        FromDate.SelectedDate = DateTime.Now.Date.AddDays(-30);
        ToDate.SelectedDate = DateTime.Now.Date;
    }

    public async Task LoadAsync() => await GenerateSelectedAsync();

    private async void Generate_Click(object sender, RoutedEventArgs e) => await GenerateSelectedAsync();

    private async Task GenerateSelectedAsync()
    {
        if (!_session.CurrentStoreId.HasValue || ReportCombo.SelectedValue is not ReportKind kind) return;
        var fromUtc = (FromDate.SelectedDate ?? DateTime.Now.Date.AddDays(-30)).Date.ToUniversalTime();
        var toUtc = (ToDate.SelectedDate ?? DateTime.Now.Date).Date.AddDays(1).ToUniversalTime();

        _currentReport = await _reportingService.GenerateReportAsync(_session.CurrentStoreId.Value, kind, fromUtc, toUtc);
        SummaryText.Text = $"{_currentReport.Title} — {_currentReport.SummaryLine}";

        var dt = new DataTable();
        foreach (var col in _currentReport.Columns) dt.Columns.Add(col);
        foreach (var row in _currentReport.Rows) dt.Rows.Add(row.Cast<object>().ToArray());
        ReportGrid.ItemsSource = dt.DefaultView;
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null) return;
        InvoicePrinter.PrintTable(_currentReport.Title, _currentReport.SummaryLine, _currentReport.Columns, _currentReport.Rows);
    }

    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null) return;
        var sfd = new SaveFileDialog { Filter = "CSV (Excel)|*.csv", FileName = $"dakkani-report-{DateTime.Now:yyyyMMdd}.csv" };
        if (sfd.ShowDialog() != true) return;
        var res = await _reportingService.ExportReportToCsvAsync(_currentReport, sfd.FileName);
        MessageBox.Show(res.IsSuccess ? $"تم التصدير إلى:\n{res.Data}" : res.ErrorMessage, "تصدير CSV",
            MessageBoxButton.OK, res.IsSuccess ? MessageBoxImage.Information : MessageBoxImage.Warning,
            MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
    }

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null || _session.CurrentStore is null) return;
        var sfd = new SaveFileDialog { Filter = "HTML (قابل للطباعة/PDF)|*.html", FileName = $"dakkani-report-{DateTime.Now:yyyyMMdd}.html" };
        if (sfd.ShowDialog() != true) return;
        var res = await _reportingService.ExportReportToHtmlAsync(_currentReport, _session.CurrentStore, sfd.FileName);
        MessageBox.Show(res.IsSuccess ? $"تم التصدير إلى:\n{res.Data}" : res.ErrorMessage, "تصدير HTML",
            MessageBoxButton.OK, res.IsSuccess ? MessageBoxImage.Information : MessageBoxImage.Warning,
            MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
    }
}
