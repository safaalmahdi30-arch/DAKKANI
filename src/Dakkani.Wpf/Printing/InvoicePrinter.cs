using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;

namespace Dakkani.Wpf.Printing;

/// <summary>
/// Native offline WPF FlowDocument printer supporting A4 invoices, 58mm/80mm thermal receipts,
/// party account statements, and Microsoft Print to PDF — zero cloud/external dependencies.
/// </summary>
public static class InvoicePrinter
{
    public static void PrintSaleInvoice(Store store, SaleInvoice invoice, bool thermal = false)
    {
        var doc = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new FontFamily("Tajawal, Segoe UI"),
            FontSize = thermal ? 11 : 13,
            PagePadding = thermal ? new Thickness(12) : new Thickness(40),
            PageWidth = thermal ? (store.ThermalPaperWidthMm == 58 ? 220 : 300) : 793.7,
            ColumnWidth = double.PositiveInfinity,
            Background = Brushes.White,
            Foreground = Brushes.Black
        };

        var header = new Paragraph { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        header.Inlines.Add(new Run(store.Name + "\n") { FontSize = thermal ? 15 : 22, FontWeight = FontWeights.Bold });
        if (!string.IsNullOrWhiteSpace(store.InvoiceHeaderText))
            header.Inlines.Add(new Run(store.InvoiceHeaderText + "\n") { FontSize = thermal ? 10 : 12 });
        if (!string.IsNullOrWhiteSpace(store.Address))
            header.Inlines.Add(new Run(store.Address + "\n"));
        if (!string.IsNullOrWhiteSpace(store.Phone))
            header.Inlines.Add(new Run("هاتف: " + store.Phone + "\n"));
        header.Inlines.Add(new Run($"فاتورة مبيعات رقم: {invoice.InvoiceNumber}") { FontWeight = FontWeights.Bold });
        doc.Blocks.Add(header);

        var meta = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        meta.Inlines.Add(new Run($"التاريخ: {invoice.InvoiceDateUtc.ToLocalTime():yyyy-MM-dd HH:mm}\n"));
        meta.Inlines.Add(new Run($"الزبون: {invoice.CustomerNameSnapshot}\n"));
        meta.Inlines.Add(new Run($"البائع: {invoice.Username}"));
        doc.Blocks.Add(meta);

        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        table.Columns.Add(new TableColumn { Width = new GridLength(thermal ? 2.2 : 3.0, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(0.9, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(1.1, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(1.2, GridUnitType.Star) });

        var headerGroup = new TableRowGroup();
        var hRow = new TableRow { Background = Brushes.WhiteSmoke, FontWeight = FontWeights.Bold };
        AddCell(hRow, "الصنف");
        AddCell(hRow, "الكمية");
        AddCell(hRow, "السعر");
        AddCell(hRow, "الإجمالي");
        headerGroup.Rows.Add(hRow);
        table.RowGroups.Add(headerGroup);

        var bodyGroup = new TableRowGroup();
        foreach (var item in invoice.Items)
        {
            var r = new TableRow();
            AddCell(r, item.ProductNameSnapshot);
            AddCell(r, item.Quantity.ToString("0.####"));
            AddCell(r, item.UnitPrice.ToString("N2"));
            AddCell(r, item.LineTotal.ToString("N2"));
            bodyGroup.Rows.Add(r);
        }
        table.RowGroups.Add(bodyGroup);
        doc.Blocks.Add(table);

        var sym = store.CurrencySymbol;
        var totals = new Paragraph { Margin = new Thickness(0, 10, 0, 8), TextAlignment = TextAlignment.Left };
        totals.Inlines.Add(new Run($"الإجمالي الفرعي: {MoneyRules.Format(invoice.Subtotal, sym)}\n"));
        if (invoice.DiscountAmount > 0m)
            totals.Inlines.Add(new Run($"الخصم: {MoneyRules.Format(invoice.DiscountAmount, sym)}\n"));
        totals.Inlines.Add(new Run($"الصافي المطلوب: {MoneyRules.Format(invoice.NetTotal, sym)}\n") { FontWeight = FontWeights.Bold, FontSize = thermal ? 12 : 15 });
        totals.Inlines.Add(new Run($"المدفوع: {MoneyRules.Format(invoice.PaidAmount, sym)}\n"));
        totals.Inlines.Add(new Run($"المتبقي: {MoneyRules.Format(invoice.RemainingAmount, sym)}"));
        doc.Blocks.Add(totals);

        if (!string.IsNullOrWhiteSpace(store.InvoiceFooterText))
        {
            doc.Blocks.Add(new Paragraph(new Run(store.InvoiceFooterText)) { TextAlignment = TextAlignment.Center, FontSize = thermal ? 10 : 12 });
        }

        PrintDocument(doc, $"فاتورة {invoice.InvoiceNumber}");
    }

    public static void PrintTable(string title, string subtitle, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var doc = new FlowDocument
        {
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new FontFamily("Tajawal, Segoe UI"),
            FontSize = 11.5,
            PagePadding = new Thickness(32),
            PageWidth = 793.7,
            ColumnWidth = double.PositiveInfinity,
            Background = Brushes.White,
            Foreground = Brushes.Black
        };

        doc.Blocks.Add(new Paragraph(new Run(title)) { FontSize = 18, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center });
        doc.Blocks.Add(new Paragraph(new Run(subtitle)) { FontSize = 11.5, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });

        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        for (var i = 0; i < columns.Count; i++) table.Columns.Add(new TableColumn());

        var hg = new TableRowGroup();
        var hr = new TableRow { Background = Brushes.WhiteSmoke, FontWeight = FontWeights.Bold };
        foreach (var c in columns) AddCell(hr, c);
        hg.Rows.Add(hr);
        table.RowGroups.Add(hg);

        var bg = new TableRowGroup();
        foreach (var row in rows)
        {
            var r = new TableRow();
            foreach (var cell in row) AddCell(r, cell);
            bg.Rows.Add(r);
        }
        table.RowGroups.Add(bg);
        doc.Blocks.Add(table);

        PrintDocument(doc, title);
    }

    private static void AddCell(TableRow row, string text)
    {
        row.Cells.Add(new TableCell(new Paragraph(new Run(text)) { Margin = new Thickness(0) })
        {
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0.5),
            Padding = new Thickness(5, 4, 5, 4)
        });
    }

    private static void PrintDocument(FlowDocument doc, string jobName)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() == true)
        {
            dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, jobName);
        }
    }
}
