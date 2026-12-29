using Dakkani.Application.Abstractions;

namespace Dakkani.Infrastructure.Storage;

/// <summary>
/// Resolves persistent storage completely outside the installation directory:
/// - Windows: %LOCALAPPDATA%\DAKKANI
/// - Linux/macOS: ~/.local/share/DAKKANI
/// </summary>
public sealed class AppPaths : IAppPaths
{
    public AppPaths(string? customRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(customRoot))
        {
            DataRoot = Path.GetFullPath(customRoot);
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local",
                    "share");
            }
            DataRoot = Path.Combine(localAppData, "DAKKANI");
        }

        DatabaseFilePath = Path.Combine(DataRoot, "Data", "dakkani.db");
        BackupsDirectory = Path.Combine(DataRoot, "Backups");
        LogsDirectory = Path.Combine(DataRoot, "Logs");
        LogosDirectory = Path.Combine(DataRoot, "Logos");
        ProductImagesDirectory = Path.Combine(DataRoot, "ProductImages");
        PreferencesFilePath = Path.Combine(DataRoot, "preferences.json");
    }

    public string DataRoot { get; }
    public string DatabaseFilePath { get; }
    public string BackupsDirectory { get; }
    public string LogsDirectory { get; }
    public string LogosDirectory { get; }
    public string ProductImagesDirectory { get; }
    public string PreferencesFilePath { get; }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(DatabaseFilePath)!);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(LogosDirectory);
        Directory.CreateDirectory(ProductImagesDirectory);
    }
}
