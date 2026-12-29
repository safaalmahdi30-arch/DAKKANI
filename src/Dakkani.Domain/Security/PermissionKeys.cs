using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Security;

/// <summary>
/// Fine-grained permission keys enforced across Application and Presentation layers.
/// </summary>
public static class PermissionKeys
{
    public const string DashboardView = "dashboard.view";
    public const string PosSell = "pos.sell";
    public const string PosEditPrice = "pos.edit_price";
    public const string PosApplyDiscount = "pos.apply_discount";
    public const string PosReturn = "pos.return";
    public const string PosVoid = "pos.void";
    public const string PosReprint = "pos.reprint";

    public const string ProductsView = "products.view";
    public const string ProductsManage = "products.manage";
    public const string ProductsEditCost = "products.edit_cost";
    public const string ProductsImportExport = "products.import_export";

    public const string CategoriesManage = "categories.manage";
    public const string InventoryView = "inventory.view";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryCount = "inventory.count";

    public const string PurchasesView = "purchases.view";
    public const string PurchasesManage = "purchases.manage";
    public const string PurchasesReturn = "purchases.return";

    public const string CustomersView = "customers.view";
    public const string CustomersManage = "customers.manage";
    public const string CustomersCollectDebt = "customers.collect_debt";

    public const string SuppliersView = "suppliers.view";
    public const string SuppliersManage = "suppliers.manage";
    public const string SuppliersPay = "suppliers.pay";

    public const string CashboxView = "cashbox.view";
    public const string CashboxManage = "cashbox.manage";
    public const string CashboxDailyClose = "cashbox.daily_close";

    public const string ExpensesView = "expenses.view";
    public const string ExpensesManage = "expenses.manage";

    public const string AccountingView = "accounting.view";
    public const string ReportsView = "reports.view";
    public const string ReportsFinancialSensitive = "reports.financial_sensitive";
    public const string ReportsExport = "reports.export";

    public const string UsersManage = "users.manage";
    public const string AuditLogView = "audit.view";
    public const string SettingsManage = "settings.manage";
    public const string BackupManage = "backup.manage";
    public const string StoresManage = "stores.manage";

    public static readonly IReadOnlyList<string> All =
    [
        DashboardView,
        PosSell, PosEditPrice, PosApplyDiscount, PosReturn, PosVoid, PosReprint,
        ProductsView, ProductsManage, ProductsEditCost, ProductsImportExport,
        CategoriesManage,
        InventoryView, InventoryAdjust, InventoryCount,
        PurchasesView, PurchasesManage, PurchasesReturn,
        CustomersView, CustomersManage, CustomersCollectDebt,
        SuppliersView, SuppliersManage, SuppliersPay,
        CashboxView, CashboxManage, CashboxDailyClose,
        ExpensesView, ExpensesManage,
        AccountingView,
        ReportsView, ReportsFinancialSensitive, ReportsExport,
        UsersManage, AuditLogView, SettingsManage, BackupManage, StoresManage
    ];

    public static IReadOnlyList<string> GetDefaultPermissionsForRole(UserRole role) => role switch
    {
        UserRole.Admin => All,
        UserRole.Cashier =>
        [
            DashboardView,
            PosSell, PosApplyDiscount, PosReprint,
            ProductsView,
            CustomersView, CustomersManage, CustomersCollectDebt,
            CashboxView
        ],
        UserRole.InventoryManager =>
        [
            DashboardView,
            ProductsView, ProductsManage, ProductsImportExport,
            CategoriesManage,
            InventoryView, InventoryAdjust, InventoryCount,
            PurchasesView, PurchasesManage, PurchasesReturn,
            SuppliersView,
            ReportsView
        ],
        UserRole.Accountant =>
        [
            DashboardView,
            ProductsView,
            PurchasesView,
            CustomersView, CustomersCollectDebt,
            SuppliersView, SuppliersPay,
            CashboxView, CashboxManage, CashboxDailyClose,
            ExpensesView, ExpensesManage,
            AccountingView,
            ReportsView, ReportsFinancialSensitive, ReportsExport,
            AuditLogView
        ],
        _ => []
    };

    public static string GetArabicDisplayName(string permissionKey) => permissionKey switch
    {
        DashboardView => "عرض لوحة التحكم",
        PosSell => "البيع في نقطة البيع",
        PosEditPrice => "تعديل سعر البيع أثناء الفاتورة",
        PosApplyDiscount => "منح الخصومات",
        PosReturn => "تنفيذ مرتجع مبيعات",
        PosVoid => "إلغاء الفواتير (عكس محاسبي)",
        PosReprint => "إعادة طباعة الفواتير",
        ProductsView => "عرض الأصناف",
        ProductsManage => "إضافة وتعديل الأصناف",
        ProductsEditCost => "تعديل سعر الشراء والتكلفة",
        ProductsImportExport => "استيراد وتصدير الأصناف",
        CategoriesManage => "إدارة التصنيفات والوحدات",
        InventoryView => "عرض المخزون والحركات",
        InventoryAdjust => "تنفيذ التسويات والإدخال والإخراج",
        InventoryCount => "تنفيذ الجرد الفعلي",
        PurchasesView => "عرض المشتريات",
        PurchasesManage => "إنشاء فواتير المشتريات",
        PurchasesReturn => "مرتجع المشتريات",
        CustomersView => "عرض الزبائن",
        CustomersManage => "إضافة وتعديل الزبائن",
        CustomersCollectDebt => "تحصيل ديون الزبائن",
        SuppliersView => "عرض الموردين",
        SuppliersManage => "إضافة وتعديل الموردين",
        SuppliersPay => "سداد مستحقات الموردين",
        CashboxView => "عرض الصندوق والخزينة",
        CashboxManage => "إضافة حركات قبض وصرف",
        CashboxDailyClose => "إقفال الصندوق اليومي",
        ExpensesView => "عرض المصروفات",
        ExpensesManage => "تسجيل المصروفات وتصنيفاتها",
        AccountingView => "الاطلاع على الحسابات والأرباح",
        ReportsView => "عرض التقارير العامة",
        ReportsFinancialSensitive => "الاطلاع على التقارير المالية والأرباح",
        ReportsExport => "تصدير التقارير (PDF / Excel / CSV)",
        UsersManage => "إدارة المستخدمين والصلاحيات",
        AuditLogView => "عرض سجل التدقيق",
        SettingsManage => "تعديل إعدادات المحل",
        BackupManage => "إدارة النسخ الاحتياطي والاستعادة",
        StoresManage => "إنشاء وإدارة المحلات",
        _ => permissionKey
    };
}
