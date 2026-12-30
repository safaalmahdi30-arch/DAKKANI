using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace Dakkani.Wpf.Views;

public partial class MainWindow : Window
{
    private readonly ICurrentSession _session;
    private readonly IAuthService _authService;
    private readonly IStoreService _storeService;
    private readonly IUserService _userService;
    private readonly IBackupService _backupService;
    private readonly IDashboardSummaryService _dashboardService;
    private readonly ILocalPreferencesService _preferences;
    private readonly IAppPaths _appPaths;
    private readonly ICategoryService _categoryService;
    private readonly IUnitService _unitService;
    private readonly IProductService _productService;
    private readonly IInventoryService _inventoryService;

    private ThemeMode _currentTheme = ThemeMode.Light;
    private Guid? _editingCategoryId;
    private Guid? _editingUnitId;
    private bool _suppressProductFilter;

    public MainWindow()
    {
        InitializeComponent();

        _session = App.Services.GetRequiredService<ICurrentSession>();
        _authService = App.Services.GetRequiredService<IAuthService>();
        _storeService = App.Services.GetRequiredService<IStoreService>();
        _userService = App.Services.GetRequiredService<IUserService>();
        _backupService = App.Services.GetRequiredService<IBackupService>();
        _dashboardService = App.Services.GetRequiredService<IDashboardSummaryService>();
        _preferences = App.Services.GetRequiredService<ILocalPreferencesService>();
        _appPaths = App.Services.GetRequiredService<IAppPaths>();
        _categoryService = App.Services.GetRequiredService<ICategoryService>();
        _unitService = App.Services.GetRequiredService<IUnitService>();
        _productService = App.Services.GetRequiredService<IProductService>();
        _inventoryService = App.Services.GetRequiredService<IInventoryService>();

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshHeaderFromSession();
        DataPathBox.Text = _appPaths.DataRoot;
        _currentTheme = _session.CurrentStore?.ThemeMode ?? ThemeMode.Light;
        ThemeToggleButton.Content = _currentTheme == ThemeMode.Dark ? "الوضع النهاري" : "الوضع الليلي";

        await RefreshDashboardAsync();
        await RefreshSettingsAndBackupsAsync();
    }

    private void RefreshHeaderFromSession()
    {
        SidebarStoreName.Text = _session.CurrentStore?.Name ?? "دكاني";
        TopUserName.Text = _session.CurrentUser?.FullName ?? _session.CurrentUsername;
        TopUserRole.Text = _session.CurrentUser?.Role switch
        {
            UserRole.Admin => "مدير النظام",
            UserRole.Cashier => "كاشير",
            UserRole.InventoryManager => "مسؤول المخزون",
            UserRole.Accountant => "محاسب",
            _ => "مستخدم"
        };
    }

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb) return;
        var section = rb.Tag?.ToString() ?? "Dashboard";

        DashboardPanel.Visibility = Visibility.Collapsed;
        PosPanel.Visibility = Visibility.Collapsed;
        ProductsPanel.Visibility = Visibility.Collapsed;
        CategoriesPanel.Visibility = Visibility.Collapsed;
        InventoryPanel.Visibility = Visibility.Collapsed;
        PurchasesPanel.Visibility = Visibility.Collapsed;
        PartiesPanel.Visibility = Visibility.Collapsed;
        CashboxPanel.Visibility = Visibility.Collapsed;
        ExpensesPanel.Visibility = Visibility.Collapsed;
        AccountingPanel.Visibility = Visibility.Collapsed;
        ReportsPanel.Visibility = Visibility.Collapsed;
        UsersPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        RoadmapPanel.Visibility = Visibility.Collapsed;

        switch (section)
        {
            case "Dashboard":
                PageTitleText.Text = "لوحة التحكم";
                PageSubtitleText.Text = "نظرة عامة بسيطة ومباشرة من قاعدة البيانات المحلية";
                DashboardPanel.Visibility = Visibility.Visible;
                await RefreshDashboardAsync();
                break;

            case "Pos":
                if (!_session.HasPermission(PermissionKeys.PosSell))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية نقطة البيع.");
                    return;
                }
                PageTitleText.Text = "نقطة البيع (POS)";
                PageSubtitleText.Text = "بيع سريع بالباركود، نقدي وآجل وجزئي، طباعة A4 وحرارية، مرتجعات وإلغاء عكسي";
                PosPanel.Visibility = Visibility.Visible;
                await PosPanel.LoadAsync();
                break;

            case "Products":
                if (!_session.HasPermission(PermissionKeys.ProductsView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض الأصناف والمنتجات.");
                    return;
                }
                PageTitleText.Text = "الأصناف والمنتجات";
                PageSubtitleText.Text = "إدارة الأصناف والباركود والوحدات الإضافية والمتغيرات وسجل الأسعار";
                ProductsPanel.Visibility = Visibility.Visible;
                await LoadProductFiltersAndRefreshAsync();
                break;

            case "Categories":
                if (!_session.HasPermission(PermissionKeys.CategoriesManage))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية إدارة التصنيفات والوحدات.");
                    return;
                }
                PageTitleText.Text = "التصنيفات والوحدات";
                PageSubtitleText.Text = "تنظيم التصنيفات ووحدات القياس والبيع مع منع حذف العناصر المرتبطة";
                CategoriesPanel.Visibility = Visibility.Visible;
                await RefreshCategoriesAndUnitsAsync();
                break;

            case "Inventory":
                if (!_session.HasPermission(PermissionKeys.InventoryView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض المخزون والجرد.");
                    return;
                }
                PageTitleText.Text = "المخزون والجرد";
                PageSubtitleText.Text = "حركات موثقة، متوسط مرجح متحرك، جرد فعلي، وتنبيهات انخفاض المخزون";
                InventoryPanel.Visibility = Visibility.Visible;
                await RefreshInventoryAsync();
                break;

            case "Purchases":
                if (!_session.HasPermission(PermissionKeys.PurchasesView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض المشتريات.");
                    return;
                }
                PageTitleText.Text = "المشتريات";
                PageSubtitleText.Text = "فواتير الشراء والمرتجعات مع تحديث تلقائي للمخزون والمتوسط المرجح";
                PurchasesPanel.Visibility = Visibility.Visible;
                await PurchasesPanel.LoadAsync();
                break;

            case "Customers":
                if (!_session.HasPermission(PermissionKeys.CustomersView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض الزبائن.");
                    return;
                }
                PageTitleText.Text = "الزبائن والديون";
                PageSubtitleText.Text = "إدارة الزبائن وتحصيل الديون (دون تكرار المبيعات) وكشوف الحسابات";
                PartiesPanel.Visibility = Visibility.Visible;
                await PartiesPanel.LoadAsync(isCustomer: true);
                break;

            case "Suppliers":
                if (!_session.HasPermission(PermissionKeys.SuppliersView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض الموردين.");
                    return;
                }
                PageTitleText.Text = "الموردون";
                PageSubtitleText.Text = "إدارة الموردين وسداد المستحقات وكشوف الحسابات";
                PartiesPanel.Visibility = Visibility.Visible;
                await PartiesPanel.LoadAsync(isCustomer: false);
                break;

            case "Cashbox":
                if (!_session.HasPermission(PermissionKeys.CashboxView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض الصندوق.");
                    return;
                }
                PageTitleText.Text = "الصندوق والخزينة";
                PageSubtitleText.Text = "المقبوضات والمدفوعات وإيداعات رأس المال والإقفال اليومي";
                CashboxPanel.Visibility = Visibility.Visible;
                await CashboxPanel.LoadAsync();
                break;

            case "Expenses":
                if (!_session.HasPermission(PermissionKeys.ExpensesView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض المصروفات.");
                    return;
                }
                PageTitleText.Text = "المصروفات";
                PageSubtitleText.Text = "تسجيل المصروفات التشغيلية وتصنيفاتها";
                ExpensesPanel.Visibility = Visibility.Visible;
                await ExpensesPanel.LoadAsync();
                break;

            case "Accounting":
                if (!_session.HasPermission(PermissionKeys.AccountingView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية الاطلاع على الحسابات والأرباح.");
                    return;
                }
                PageTitleText.Text = "الحسابات والأرباح";
                PageSubtitleText.Text = "قائمة الدخل، ميزان المراجعة المتوازن، وسجل القيود المزدوجة";
                AccountingPanel.Visibility = Visibility.Visible;
                await AccountingPanel.LoadAsync();
                break;

            case "Reports":
                if (!_session.HasPermission(PermissionKeys.ReportsView))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية عرض التقارير.");
                    return;
                }
                PageTitleText.Text = "مركز التقارير";
                PageSubtitleText.Text = "التقارير الـ 15 الكاملة مع الطباعة وPDF والتصدير إلى CSV وHTML";
                ReportsPanel.Visibility = Visibility.Visible;
                await ReportsPanel.LoadAsync();
                break;

            case "Users":
                if (!_session.HasPermission(PermissionKeys.UsersManage))
                {
                    ShowRoadmap("صلاحية مطلوبة", "حماية الصلاحيات", "حسابك الحالي لا يملك صلاحية إدارة المستخدمين والصلاحيات.");
                    return;
                }
                PageTitleText.Text = "المستخدمون والصلاحيات";
                PageSubtitleText.Text = "إدارة حسابات الموظفين والأدوار والصلاحيات التفصيلية";
                UsersPanel.Visibility = Visibility.Visible;
                await RefreshUsersAsync();
                break;

            case "Settings":
                PageTitleText.Text = "الإعدادات والنسخ الاحتياطي";
                PageSubtitleText.Text = "بيانات المحل، الطباعة، الوضع الليلي، النسخ الاحتياطي والاستعادة";
                SettingsPanel.Visibility = Visibility.Visible;
                await RefreshSettingsAndBackupsAsync();
                break;
        }
    }

    private void ShowRoadmap(string badge, string title, string description)
    {
        PageTitleText.Text = title;
        PageSubtitleText.Text = badge;
        RoadmapPhaseBadge.Text = badge;
        RoadmapTitle.Text = title;
        RoadmapDescription.Text = description;
        RoadmapPanel.Visibility = Visibility.Visible;
    }

    // ===== 1. DASHBOARD =====

    private async Task RefreshDashboardAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var symbol = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        var snap = await _dashboardService.GetSnapshotAsync(_session.CurrentStoreId.Value);

        KpiTodaySales.Text = MoneyRules.Format(snap.TodaySales, symbol);
        KpiCashSalesSub.Text = $"نقدي: {MoneyRules.RoundAmount(snap.TodayCashSales):N2} | آجل: {MoneyRules.RoundAmount(snap.TodayCreditSales):N2}";
        KpiTodayProfit.Text = MoneyRules.Format(snap.TodayNetProfit, symbol);
        KpiCashbox.Text = MoneyRules.Format(snap.CashboxBalance, symbol);
        KpiCashFlowSub.Text = $"قبض: {MoneyRules.RoundAmount(snap.TodayReceipts):N2} | صرف: {MoneyRules.RoundAmount(snap.TodayPayments):N2}";
        KpiCustomerDebts.Text = MoneyRules.Format(snap.CustomerDebts, symbol);
        KpiSupplierDebtsSub.Text = $"للموردين: {MoneyRules.Format(snap.SupplierPayables, symbol)}";

        KpiReceipts.Text = MoneyRules.Format(snap.TodayReceipts, symbol);
        KpiPayments.Text = MoneyRules.Format(snap.TodayPayments, symbol);
        KpiInventoryValue.Text = MoneyRules.Format(snap.InventoryValue, symbol);
        KpiProductCount.Text = snap.ProductCount.ToString("N0");
        KpiLowStock.Text = snap.LowStockCount.ToString("N0");

        DashUsersCountBadge.Text = snap.UsersCount.ToString("N0");
        DashUsersGrid.ItemsSource = snap.Users;

        DashAccountsCountBadge.Text = snap.AccountsCount.ToString("N0");
        DashAccountsGrid.ItemsSource = snap.Accounts;

        RecentAuditGrid.ItemsSource = snap.RecentActivityItems;
    }

    private async void RefreshDashboard_Click(object sender, RoutedEventArgs e)
    {
        DashboardNoticeText.Visibility = Visibility.Collapsed;
        await RefreshDashboardAsync();
    }

    private async void QuickAddProduct_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.HasPermission(PermissionKeys.ProductsManage))
        {
            SetInlineMessage(DashboardNoticeText, "حسابك لا يملك صلاحية إضافة الأصناف.", false);
            return;
        }
        var dialog = new ProductEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            SetInlineMessage(DashboardNoticeText, "تم إضافة الصنف وتحديث لوحة التحكم بنجاح.", true);
            await RefreshDashboardAsync();
        }
    }

    private async void QuickAddUser_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.HasPermission(PermissionKeys.UsersManage))
        {
            SetInlineMessage(DashboardNoticeText, "حسابك لا يملك صلاحية إضافة المستخدمين.", false);
            return;
        }
        var dialog = new AddUserWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            SetInlineMessage(DashboardNoticeText, "تم إضافة المستخدم وتحديث لوحة التحكم بنجاح.", true);
            await RefreshDashboardAsync();
        }
    }

    private async void QuickBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.HasPermission(PermissionKeys.BackupManage))
        {
            SetInlineMessage(DashboardNoticeText, "حسابك لا يملك صلاحية إنشاء النسخ الاحتياطية.", false);
            return;
        }
        var res = await _backupService.CreateBackupAsync(label: "dashboard");
        SetInlineMessage(
            DashboardNoticeText,
            res.IsSuccess ? $"تم إنشاء نسخة احتياطية سليمة: {res.Data?.FileName}" : res.ErrorMessage,
            res.IsSuccess);
        await RefreshDashboardAsync();
    }

    private void QuickOpenPos_Click(object sender, RoutedEventArgs e) => NavPos.IsChecked = true;
    private void QuickOpenProducts_Click(object sender, RoutedEventArgs e) => NavProducts.IsChecked = true;
    private void QuickOpenInventory_Click(object sender, RoutedEventArgs e) => NavInventory.IsChecked = true;
    private void QuickOpenUsers_Click(object sender, RoutedEventArgs e) => NavUsers.IsChecked = true;
    private void QuickOpenAccounting_Click(object sender, RoutedEventArgs e) => NavAccounting.IsChecked = true;
    private void QuickOpenSettings_Click(object sender, RoutedEventArgs e) => NavSettings.IsChecked = true;

    // ===== 3. PRODUCTS =====

    private async Task LoadProductFiltersAndRefreshAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        _suppressProductFilter = true;
        try
        {
            var cats = await _categoryService.GetAllAsync(_session.CurrentStoreId.Value);
            var list = new List<Category> { new() { Id = Guid.Empty, Name = "كل التصنيفات" } };
            list.AddRange(cats);
            ProductCategoryFilter.ItemsSource = list;
            ProductCategoryFilter.SelectedIndex = 0;
        }
        finally
        {
            _suppressProductFilter = false;
        }

        await RefreshProductsAsync();
    }

    private async Task RefreshProductsAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;

        Guid? catId = ProductCategoryFilter.SelectedValue is Guid g && g != Guid.Empty ? g : null;
        var statusTag = (ProductStatusFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All";

        var items = await _productService.GetProductsAsync(new ProductFilter(
            StoreId: _session.CurrentStoreId.Value,
            SearchText: ProductSearchBox.Text,
            CategoryId: catId,
            LowStockOnly: statusTag == "Low",
            OutOfStockOnly: statusTag == "Out"));

        ProductsGrid.ItemsSource = items;
        var totalValue = items.Sum(x => x.CurrentQuantity * x.AverageCost);
        var symbol = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        ProductsStatusText.Text = $"عدد الأصناف المعروضة: {items.Count:N0} | القيمة الإجمالية (بمتوسط التكلفة): {MoneyRules.Format(totalValue, symbol)}";
    }

    private async void ProductSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded && !_suppressProductFilter && ProductsPanel.Visibility == Visibility.Visible)
            await RefreshProductsAsync();
    }

    private async void ProductFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_suppressProductFilter && ProductsPanel.Visibility == Visibility.Visible)
            await RefreshProductsAsync();
    }

    private async void AddProduct_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ProductEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await RefreshProductsAsync();
        }
    }

    private async void EditProduct_Click(object sender, RoutedEventArgs e) => await OpenSelectedProductEditorAsync();

    private async void ProductsGrid_DoubleClick(object sender, MouseButtonEventArgs e) => await OpenSelectedProductEditorAsync();

    private async Task OpenSelectedProductEditorAsync()
    {
        if (ProductsGrid.SelectedItem is not ProductListItem item) return;
        var dialog = new ProductEditorWindow(item.Id) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await RefreshProductsAsync();
        }
    }

    private void ProductHistory_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || ProductsGrid.SelectedItem is not ProductListItem item) return;
        var dialog = new ProductHistoryWindow(_session.CurrentStoreId.Value, item.Id, item.Name) { Owner = this };
        dialog.ShowDialog();
    }

    private async void ExportProducts_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var sfd = new SaveFileDialog
        {
            Filter = "CSV (Excel)|*.csv",
            FileName = $"dakkani-products-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (sfd.ShowDialog() != true) return;

        var res = await _productService.ExportToCsvAsync(_session.CurrentStoreId.Value, sfd.FileName);
        ShowMessage(res.IsSuccess ? $"تم تصدير الأصناف إلى:\n{res.Data}" : res.ErrorMessage, res.IsSuccess);
    }

    private async void ImportProducts_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var ofd = new OpenFileDialog
        {
            Filter = "CSV (Excel)|*.csv"
        };
        if (ofd.ShowDialog() != true) return;

        var res = await _productService.ImportFromCsvAsync(_session.CurrentStoreId.Value, ofd.FileName);
        if (!res.IsSuccess || res.Data is null)
        {
            ShowMessage(res.ErrorMessage, false);
            return;
        }

        var msg = $"تم استيراد {res.Data.ImportedCount} صنف بنجاح.\nتم تخطي: {res.Data.SkippedCount}";
        if (res.Data.Errors.Count > 0)
            msg += "\n\nالأخطاء:\n" + string.Join("\n", res.Data.Errors.Take(8));
        ShowMessage(msg, true);
        await RefreshProductsAsync();
    }

    private async void DeleteProduct_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || ProductsGrid.SelectedItem is not ProductListItem item) return;
        var confirm = MessageBox.Show(
            $"هل تريد حذف أو إيقاف الصنف: {item.Name}؟\n(إذا كان للصنف حركات مخزنية سابقة فسيتم إيقافه فقط لحماية السجل التاريخي).",
            "تأكيد",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        if (confirm != MessageBoxResult.Yes) return;

        var res = await _productService.DeleteOrDeactivateAsync(_session.CurrentStoreId.Value, item.Id);
        ShowMessage(res.IsSuccess ? "تم تنفيذ العملية بنجاح." : res.ErrorMessage, res.IsSuccess);
        await RefreshProductsAsync();
    }

    // ===== 4. CATEGORIES & UNITS =====

    private async Task RefreshCategoriesAndUnitsAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        CategoriesGrid.ItemsSource = await _categoryService.GetAllAsync(_session.CurrentStoreId.Value);
        UnitsMainGrid.ItemsSource = await _unitService.GetAllAsync(_session.CurrentStoreId.Value);
    }

    private void CategoriesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoriesGrid.SelectedItem is Category c)
        {
            _editingCategoryId = c.Id;
            CategoryNameBox.Text = c.Name;
        }
    }

    private async void AddOrUpdateCategory_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var req = new CategoryRequest(_session.CurrentStoreId.Value, CategoryNameBox.Text);
        var res = _editingCategoryId.HasValue
            ? await _categoryService.UpdateAsync(_editingCategoryId.Value, req)
            : await _categoryService.CreateAsync(req);

        SetInlineMessage(CategoryMessage, res.IsSuccess ? "تم حفظ التصنيف بنجاح." : res.ErrorMessage, res.IsSuccess);
        if (res.IsSuccess)
        {
            _editingCategoryId = null;
            CategoryNameBox.Clear();
            await RefreshCategoriesAndUnitsAsync();
        }
    }

    private async void DeleteCategory_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || CategoriesGrid.SelectedItem is not Category c) return;
        var res = await _categoryService.DeleteAsync(_session.CurrentStoreId.Value, c.Id);
        SetInlineMessage(CategoryMessage, res.IsSuccess ? "تم حذف التصنيف." : res.ErrorMessage, res.IsSuccess);
        if (res.IsSuccess)
        {
            _editingCategoryId = null;
            CategoryNameBox.Clear();
            await RefreshCategoriesAndUnitsAsync();
        }
    }

    private void UnitsMainGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UnitsMainGrid.SelectedItem is UnitOfMeasure u)
        {
            _editingUnitId = u.Id;
            UnitNameBox.Text = u.Name;
            UnitSymbolBox.Text = u.Symbol;
        }
    }

    private async void AddOrUpdateUnit_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var req = new UnitRequest(_session.CurrentStoreId.Value, UnitNameBox.Text, UnitSymbolBox.Text);
        var res = _editingUnitId.HasValue
            ? await _unitService.UpdateAsync(_editingUnitId.Value, req)
            : await _unitService.CreateAsync(req);

        SetInlineMessage(UnitMessage, res.IsSuccess ? "تم حفظ الوحدة بنجاح." : res.ErrorMessage, res.IsSuccess);
        if (res.IsSuccess)
        {
            _editingUnitId = null;
            UnitNameBox.Clear();
            UnitSymbolBox.Clear();
            await RefreshCategoriesAndUnitsAsync();
        }
    }

    private async void DeleteUnit_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue || UnitsMainGrid.SelectedItem is not UnitOfMeasure u) return;
        var res = await _unitService.DeleteAsync(_session.CurrentStoreId.Value, u.Id);
        SetInlineMessage(UnitMessage, res.IsSuccess ? "تم حذف الوحدة." : res.ErrorMessage, res.IsSuccess);
        if (res.IsSuccess)
        {
            _editingUnitId = null;
            UnitNameBox.Clear();
            UnitSymbolBox.Clear();
            await RefreshCategoriesAndUnitsAsync();
        }
    }

    // ===== 5. INVENTORY & STOCK COUNT =====

    private async Task RefreshInventoryAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var storeId = _session.CurrentStoreId.Value;
        InventoryMovementsGrid.ItemsSource = await _inventoryService.GetMovementsAsync(new StockMovementFilter(storeId));
        StockCountSessionsGrid.ItemsSource = await _inventoryService.GetStockCountSessionsAsync(storeId);
        LowStockGrid.ItemsSource = await _inventoryService.GetLowStockAlertsAsync(storeId);
    }

    private async void RefreshInventory_Click(object sender, RoutedEventArgs e) => await RefreshInventoryAsync();

    private async void StockIn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new StockMovementWindow(isInbound: true) { Owner = this };
        if (dialog.ShowDialog() == true)
            await RefreshInventoryAsync();
    }

    private async void StockOut_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new StockMovementWindow(isInbound: false) { Owner = this };
        if (dialog.ShowDialog() == true)
            await RefreshInventoryAsync();
    }

    private async void StartStockCount_Click(object sender, RoutedEventArgs e)
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var res = await _inventoryService.StartStockCountAsync(_session.CurrentStoreId.Value);
        if (!res.IsSuccess || res.Data is null)
        {
            ShowMessage(res.ErrorMessage, false);
            return;
        }
        var dialog = new StockCountWindow(_session.CurrentStoreId.Value, res.Data.Id) { Owner = this };
        dialog.ShowDialog();
        await RefreshInventoryAsync();
    }

    private async void OpenStockCount_Click(object sender, RoutedEventArgs e) => await OpenSelectedStockCountAsync();

    private async void StockCountSessionsGrid_DoubleClick(object sender, MouseButtonEventArgs e) => await OpenSelectedStockCountAsync();

    private async Task OpenSelectedStockCountAsync()
    {
        if (!_session.CurrentStoreId.HasValue || StockCountSessionsGrid.SelectedItem is not StockCountSession session) return;
        var dialog = new StockCountWindow(_session.CurrentStoreId.Value, session.Id) { Owner = this };
        dialog.ShowDialog();
        await RefreshInventoryAsync();
    }

    // ===== 13. USERS =====

    private async Task RefreshUsersAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        UsersGrid.ItemsSource = await _userService.GetStoreUsersAsync(_session.CurrentStoreId.Value);
    }

    private async void AddUser_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddUserWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await RefreshUsersAsync();
        }
    }

    private async void EditUserPermissions_Click(object sender, RoutedEventArgs e)
    {
        if (UsersGrid.SelectedItem is not AppUser selected) return;
        var dialog = new UserPermissionsWindow(selected) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            ShowMessage("تم تحديث صلاحيات المستخدم بنجاح.", true);
            await RefreshUsersAsync();
        }
    }

    private async void ToggleUserActive_Click(object sender, RoutedEventArgs e)
    {
        if (UsersGrid.SelectedItem is not AppUser selected) return;
        var result = await _userService.SetUserActiveStateAsync(selected.Id, !selected.IsActive);
        if (!result.IsSuccess)
        {
            ShowMessage(result.ErrorMessage, false);
            return;
        }
        await RefreshUsersAsync();
    }

    // ===== 14. SETTINGS & BACKUP =====

    private async Task RefreshSettingsAndBackupsAsync()
    {
        var store = _session.CurrentStore;
        if (store is not null)
        {
            SetStoreName.Text = store.Name;
            SetSlogan.Text = store.Slogan;
            SetPhone.Text = store.Phone;
            SetAddress.Text = store.Address;
            SetInvoiceHeader.Text = store.InvoiceHeaderText;
            SetInvoiceFooter.Text = store.InvoiceFooterText;
            SetPaperWidth.SelectedIndex = store.ThermalPaperWidthMm == 58 ? 1 : 0;
            SetMaxBackups.Text = store.MaxBackupCount.ToString();
            SetAutoBackup.IsChecked = store.AutoBackupEnabled;
        }

        BackupsGrid.ItemsSource = await _backupService.ListBackupsAsync();
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsMessage.Visibility = Visibility.Collapsed;
        if (!_session.CurrentStoreId.HasValue) return;

        var paperWidth = SetPaperWidth.SelectedIndex == 1 ? 58 : 80;
        var maxBackups = int.TryParse(SetMaxBackups.Text, out var parsedMax) ? parsedMax : 15;

        var result = await _storeService.UpdateStoreAsync(new StoreUpdateRequest(
            StoreId: _session.CurrentStoreId.Value,
            Name: SetStoreName.Text,
            Slogan: SetSlogan.Text,
            Phone: SetPhone.Text,
            Address: SetAddress.Text,
            InvoiceHeaderText: SetInvoiceHeader.Text,
            InvoiceFooterText: SetInvoiceFooter.Text,
            ThermalPaperWidthMm: paperWidth,
            ThemeMode: _currentTheme,
            AutoBackupEnabled: SetAutoBackup.IsChecked == true,
            BackupFolderPath: null,
            MaxBackupCount: maxBackups));

        SetInlineMessage(SettingsMessage, result.IsSuccess ? "تم حفظ إعدادات المحل بنجاح." : result.ErrorMessage, result.IsSuccess);
        if (result.IsSuccess) RefreshHeaderFromSession();
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        BackupMessage.Visibility = Visibility.Collapsed;
        var result = await _backupService.CreateBackupAsync(label: "manual");
        SetInlineMessage(
            BackupMessage,
            result.IsSuccess ? $"تم إنشاء النسخة والتحقق من سلامتها: {result.Data?.FileName}" : result.ErrorMessage,
            result.IsSuccess);
        BackupsGrid.ItemsSource = await _backupService.ListBackupsAsync();
    }

    private async void VerifyBackup_Click(object sender, RoutedEventArgs e)
    {
        if (BackupsGrid.SelectedItem is not BackupInfo info) return;
        var result = await _backupService.VerifyIntegrityAsync(info.FilePath);
        SetInlineMessage(
            BackupMessage,
            result.IsSuccess && result.Data
                ? $"النسخة سليمة وجاهزة للاستعادة: {info.FileName}"
                : result.ErrorMessage ?? "ملف النسخة تالف أو غير صالح.",
            result.IsSuccess && result.Data);
    }

    private async void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (BackupsGrid.SelectedItem is not BackupInfo info) return;
        var confirm = MessageBox.Show(
            $"سيتم أخذ نسخة أمان لقاعدة البيانات الحالية قبل استعادة:\n{info.FileName}\n\nهل تريد المتابعة؟",
            "تأكيد الاستعادة",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);

        if (confirm != MessageBoxResult.Yes) return;

        var result = await _backupService.RestoreBackupAsync(info.FilePath);
        SetInlineMessage(
            BackupMessage,
            result.IsSuccess ? "تمت استعادة النسخة الاحتياطية بنجاح. يُنصح بإعادة تشغيل البرنامج لتحديث كل الجلسات." : result.ErrorMessage,
            result.IsSuccess);
        await RefreshDashboardAsync();
    }

    // ===== TOP BAR ACTIONS =====

    private async void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        _currentTheme = _currentTheme == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.Light;
        App.ApplyTheme(_currentTheme);
        ThemeToggleButton.Content = _currentTheme == ThemeMode.Dark ? "الوضع النهاري" : "الوضع الليلي";

        var prefs = await _preferences.LoadAsync();
        await _preferences.SaveAsync(prefs with { ThemeMode = _currentTheme });
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ChangePasswordWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            ShowMessage("تم تغيير كلمة المرور بنجاح.", true);
    }

    private async void Lock_Click(object sender, RoutedEventArgs e)
    {
        await _authService.LockAsync();
        LockUserLabel.Text = _session.CurrentUser?.FullName ?? _session.CurrentUsername;
        UnlockPasswordBox.Clear();
        UnlockErrorText.Visibility = Visibility.Collapsed;
        LockOverlay.Visibility = Visibility.Visible;
        UnlockPasswordBox.Focus();
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e) => await PerformUnlockAsync();

    private async void UnlockPasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await PerformUnlockAsync();
    }

    private async Task PerformUnlockAsync()
    {
        UnlockErrorText.Visibility = Visibility.Collapsed;
        var result = await _authService.UnlockAsync(UnlockPasswordBox.Password);
        if (!result.IsSuccess)
        {
            UnlockErrorText.Text = result.ErrorMessage;
            UnlockErrorText.Visibility = Visibility.Visible;
            UnlockPasswordBox.Clear();
            return;
        }
        LockOverlay.Visibility = Visibility.Collapsed;
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        await _authService.LogoutAsync();
        System.Windows.Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var login = new LoginWindow();
        Hide();
        if (login.ShowDialog() == true)
        {
            RefreshHeaderFromSession();
            await RefreshDashboardAsync();
            Show();
            System.Windows.Application.Current.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        else
        {
            System.Windows.Application.Current.Shutdown();
        }
    }

    // ===== HELPERS =====

    private void SetInlineMessage(TextBlock block, string? message, bool isSuccess)
    {
        block.Text = message ?? "";
        block.Foreground = (System.Windows.Media.Brush)FindResource(isSuccess ? "BrushSuccess" : "BrushDanger");
        block.Visibility = Visibility.Visible;
    }

    private static void ShowMessage(string? message, bool isSuccess)
    {
        MessageBox.Show(
            message ?? "",
            "DAKKANI | دكاني",
            MessageBoxButton.OK,
            isSuccess ? MessageBoxImage.Information : MessageBoxImage.Warning,
            MessageBoxResult.OK,
            MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
    }
}
