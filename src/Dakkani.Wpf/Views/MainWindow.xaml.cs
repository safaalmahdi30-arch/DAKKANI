using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;
using Dakkani.Domain.Security;
using Microsoft.Extensions.DependencyInjection;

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

    private ThemeMode _currentTheme = ThemeMode.Light;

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
        UsersPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        RoadmapPanel.Visibility = Visibility.Collapsed;

        switch (section)
        {
            case "Dashboard":
                PageTitleText.Text = "لوحة التحكم";
                PageSubtitleText.Text = "ملخص فعلي ومباشر من قاعدة البيانات المحلية";
                DashboardPanel.Visibility = Visibility.Visible;
                await RefreshDashboardAsync();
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

            case "Products":
                ShowRoadmap("المرحلة الثانية", "الأصناف والمنتجات", "إدارة كاملة للأصناف والباركود والوحدات المتعددة ومعاملات التحويل والمتوسط المرجح وتاريخ تغير الأسعار واستيراد/تصدير Excel.");
                break;
            case "Categories":
                ShowRoadmap("المرحلة الثانية", "التصنيفات والوحدات", "إدارة التصنيفات والوحدات (قطعة، علبة، كرتون، كيلو...) مع منع حذف أي عنصر مرتبط بحركات أو أصناف.");
                break;
            case "Inventory":
                ShowRoadmap("المرحلة الثانية", "المخزون والجرد", "الأرصدة الافتتاحية، الإدخال والإخراج، الجرد الفعلي والتسويات والتالف، مع سجل حركة موثق لكل صنف.");
                break;
            case "Pos":
                ShowRoadmap("المرحلة الثالثة", "نقطة البيع (POS)", "شاشة بيع سريعة بالباركود والكيبورد والماوس، نقدي وآجل ودفع جزئي، الخصومات، المرتجعات، والإلغاء العكسي والطباعة.");
                break;
            case "Purchases":
                ShowRoadmap("المرحلة الرابعة", "المشتريات", "فواتير الشراء ومرتجعاتها مع تحديث تلقائي للمخزون والمتوسط المرجح المتحرك وحساب المورد.");
                break;
            case "Customers":
                ShowRoadmap("المرحلة الرابعة", "الزبائن والديون", "سجل الزبائن، الأرصدة الافتتاحية، تحصيل الديون دون تكرار المبيعات، وكشف الحساب القابل للطباعة.");
                break;
            case "Suppliers":
                ShowRoadmap("المرحلة الرابعة", "الموردون", "ملفات الموردين، الدفعات، المستحقات وكشوف الحسابات التفصيلية.");
                break;
            case "Cashbox":
                ShowRoadmap("المرحلة الخامسة", "الصندوق والخزينة", "المقبوضات والمدفوعات التفصيلية، رصيد الصندوق اللحظي، والإقفال اليومي مع تسجيل الفروقات.");
                break;
            case "Expenses":
                ShowRoadmap("المرحلة الخامسة", "المصروفات", "تصنيفات المصروفات الافتراضية والمخصصة وتسجيل المصروفات النقدية والآجلة وربطها بالصندوق والربح.");
                break;
            case "Accounting":
                ShowRoadmap("المرحلة الخامسة", "الحسابات والأرباح", "محرك القيد المزدوج، قائمة الدخل، فصل الربح عن رصيد الصندوق، وتكلفة البضاعة المباعة بالمتوسط المرجح المتحرك.");
                break;
            case "Reports":
                ShowRoadmap("المرحلة السادسة", "التقارير والطباعة", "التقارير الـ 15 الكاملة بفترات زمنية مخصصة، قوالب فواتير A4 والحراري (58/80 مم)، والتصدير إلى PDF وExcel وCSV.");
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

    private async Task RefreshDashboardAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        var symbol = _session.CurrentStore?.CurrencySymbol ?? MoneyRules.DefaultCurrencySymbol;
        var snap = await _dashboardService.GetSnapshotAsync(_session.CurrentStoreId.Value);

        KpiTodaySales.Text = MoneyRules.Format(snap.TodaySales, symbol);
        KpiTodayProfit.Text = MoneyRules.Format(snap.TodayNetProfit, symbol);
        KpiCashSales.Text = MoneyRules.Format(snap.TodayCashSales, symbol);
        KpiCreditSales.Text = MoneyRules.Format(snap.TodayCreditSales, symbol);
        KpiReceipts.Text = MoneyRules.Format(snap.TodayReceipts, symbol);
        KpiPayments.Text = MoneyRules.Format(snap.TodayPayments, symbol);
        KpiCashbox.Text = MoneyRules.Format(snap.CashboxBalance, symbol);
        KpiInventoryValue.Text = MoneyRules.Format(snap.InventoryValue, symbol);
        KpiCustomerDebts.Text = MoneyRules.Format(snap.CustomerDebts, symbol);
        KpiSupplierPayables.Text = MoneyRules.Format(snap.SupplierPayables, symbol);
        KpiProductCount.Text = snap.ProductCount.ToString("N0");
        KpiLowStock.Text = snap.LowStockCount.ToString("N0");

        RecentAuditGrid.ItemsSource = snap.RecentActivities;
    }

    private async Task RefreshUsersAsync()
    {
        if (!_session.CurrentStoreId.HasValue) return;
        UsersGrid.ItemsSource = await _userService.GetStoreUsersAsync(_session.CurrentStoreId.Value);
    }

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

    private async void RefreshDashboard_Click(object sender, RoutedEventArgs e) => await RefreshDashboardAsync();

    private async void AddUser_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddUserWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await RefreshUsersAsync();
        }
    }

    private async void ToggleUserActive_Click(object sender, RoutedEventArgs e)
    {
        if (UsersGrid.SelectedItem is not Dakkani.Domain.Entities.AppUser selected) return;
        var result = await _userService.SetUserActiveStateAsync(selected.Id, !selected.IsActive);
        if (!result.IsSuccess)
        {
            MessageBox.Show(result.ErrorMessage, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning,
                MessageBoxResult.OK, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
            return;
        }
        await RefreshUsersAsync();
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

        SettingsMessage.Text = result.IsSuccess ? "تم حفظ إعدادات المحل بنجاح." : result.ErrorMessage;
        SettingsMessage.Foreground = result.IsSuccess
            ? (System.Windows.Media.Brush)FindResource("BrushSuccess")
            : (System.Windows.Media.Brush)FindResource("BrushDanger");
        SettingsMessage.Visibility = Visibility.Visible;

        if (result.IsSuccess)
        {
            RefreshHeaderFromSession();
        }
    }

    private async void CreateBackup_Click(object sender, RoutedEventArgs e)
    {
        BackupMessage.Visibility = Visibility.Collapsed;
        var result = await _backupService.CreateBackupAsync(label: "manual");
        BackupMessage.Text = result.IsSuccess
            ? $"تم إنشاء النسخة والتحقق من سلامتها: {result.Data?.FileName}"
            : result.ErrorMessage;
        BackupMessage.Foreground = result.IsSuccess
            ? (System.Windows.Media.Brush)FindResource("BrushSuccess")
            : (System.Windows.Media.Brush)FindResource("BrushDanger");
        BackupMessage.Visibility = Visibility.Visible;

        BackupsGrid.ItemsSource = await _backupService.ListBackupsAsync();
    }

    private async void VerifyBackup_Click(object sender, RoutedEventArgs e)
    {
        if (BackupsGrid.SelectedItem is not BackupInfo info) return;
        var result = await _backupService.VerifyIntegrityAsync(info.FilePath);
        BackupMessage.Text = result.IsSuccess && result.Data
            ? $"النسخة سليمة وجاهزة للاستعادة: {info.FileName}"
            : result.ErrorMessage ?? "ملف النسخة تالف أو غير صالح.";
        BackupMessage.Foreground = result.IsSuccess && result.Data
            ? (System.Windows.Media.Brush)FindResource("BrushSuccess")
            : (System.Windows.Media.Brush)FindResource("BrushDanger");
        BackupMessage.Visibility = Visibility.Visible;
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
        BackupMessage.Text = result.IsSuccess
            ? "تمت استعادة النسخة الاحتياطية بنجاح. يُنصح بإعادة تشغيل البرنامج لتحديث كل الجلسات."
            : result.ErrorMessage;
        BackupMessage.Foreground = result.IsSuccess
            ? (System.Windows.Media.Brush)FindResource("BrushSuccess")
            : (System.Windows.Media.Brush)FindResource("BrushDanger");
        BackupMessage.Visibility = Visibility.Visible;
        await RefreshDashboardAsync();
    }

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
        {
            MessageBox.Show("تم تغيير كلمة المرور بنجاح.", "DAKKANI | دكاني", MessageBoxButton.OK,
                MessageBoxImage.Information, MessageBoxResult.OK,
                MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
        }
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
        if (e.Key == Key.Enter)
        {
            await PerformUnlockAsync();
        }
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
}
