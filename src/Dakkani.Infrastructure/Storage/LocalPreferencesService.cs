using System.Text.Json;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Enums;

namespace Dakkani.Infrastructure.Storage;

public sealed class LocalPreferencesService : ILocalPreferencesService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly IAppPaths _appPaths;

    public LocalPreferencesService(IAppPaths appPaths)
    {
        _appPaths = appPaths;
    }

    public async Task<LocalPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_appPaths.PreferencesFilePath))
            {
                return new LocalPreferences(null, null, false, ThemeMode.Light);
            }

            await using var stream = File.OpenRead(_appPaths.PreferencesFilePath);
            var prefs = await JsonSerializer.DeserializeAsync<LocalPreferences>(stream, Options, cancellationToken);
            return prefs ?? new LocalPreferences(null, null, false, ThemeMode.Light);
        }
        catch
        {
            return new LocalPreferences(null, null, false, ThemeMode.Light);
        }
    }

    public async Task SaveAsync(LocalPreferences preferences, CancellationToken cancellationToken = default)
    {
        _appPaths.EnsureDirectoriesExist();
        var tempPath = _appPaths.PreferencesFilePath + ".tmp";
        await using (var stream = File.Create(tempPath))
        {
            await JsonSerializer.SerializeAsync(stream, preferences, Options, cancellationToken);
        }
        File.Move(tempPath, _appPaths.PreferencesFilePath, overwrite: true);
    }
}
