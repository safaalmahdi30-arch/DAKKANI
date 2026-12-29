using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

/// <summary>
/// Independent shop/store profile. Every operational entity is isolated by <see cref="StoreScopedEntity.StoreId"/>.
/// Designed to expand cleanly to multi-branch and commercial licensing in the future.
/// </summary>
public class Store : BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Slogan { get; set; } = "تجارتك بين يديك";
    public string? LogoPath { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string CurrencyCode { get; set; } = MoneyRules.DefaultCurrencyCode;
    public string CurrencySymbol { get; set; } = MoneyRules.DefaultCurrencySymbol;
    public string? InvoiceHeaderText { get; set; }
    public string? InvoiceFooterText { get; set; }
    public int ThermalPaperWidthMm { get; set; } = 80;
    public ThemeMode ThemeMode { get; set; } = ThemeMode.Light;
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }
    public bool AutoBackupEnabled { get; set; } = true;
    public string? BackupFolderPath { get; set; }
    public int MaxBackupCount { get; set; } = 15;
    public bool TaxEnabled { get; set; }
    public decimal TaxPercent { get; set; }
    public int FiscalYearStartMonth { get; set; } = 1;
    public string? LicenseKey { get; set; }
}
