using System.Text.Json;
using Dakkani.Application.Abstractions;
using Dakkani.Domain.Entities;
using Dakkani.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Dakkani.Data.Services;

public sealed class AuditService : IAuditService
{
    private readonly IDbContextFactory<DakkaniDbContext> _dbFactory;
    private readonly ICurrentSession _session;

    public AuditService(IDbContextFactory<DakkaniDbContext> dbFactory, ICurrentSession session)
    {
        _dbFactory = dbFactory;
        _session = session;
    }

    public async Task RecordAsync(
        AuditAction action,
        string entityType,
        string description,
        string? entityId = null,
        object? oldValues = null,
        object? newValues = null,
        Guid? storeIdOverride = null,
        Guid? userIdOverride = null,
        string? usernameOverride = null,
        CancellationToken cancellationToken = default)
    {
        var storeId = storeIdOverride ?? _session.CurrentStoreId;
        if (!storeId.HasValue)
            return;

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var entry = new AuditLog
        {
            StoreId = storeId.Value,
            UserId = userIdOverride ?? _session.CurrentUserId,
            Username = usernameOverride ?? _session.CurrentUsername,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Description = description,
            OldValuesJson = oldValues is null ? null : JsonSerializer.Serialize(oldValues),
            NewValuesJson = newValues is null ? null : JsonSerializer.Serialize(newValues),
            MachineName = Environment.MachineName,
            TimestampUtc = DateTime.UtcNow
        };

        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditLog>> GetRecentAsync(
        Guid storeId,
        int maxCount = 200,
        CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.AuditLogs
            .AsNoTracking()
            .Where(x => x.StoreId == storeId)
            .OrderByDescending(x => x.TimestampUtc)
            .Take(Math.Clamp(maxCount, 1, 1000))
            .ToListAsync(cancellationToken);
    }
}
