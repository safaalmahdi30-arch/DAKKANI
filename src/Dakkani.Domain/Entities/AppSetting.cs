using Dakkani.Domain.Common;
using Dakkani.Domain.Enums;

namespace Dakkani.Domain.Entities;

public class AppSetting : StoreScopedEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Description { get; set; }
}

/// <summary>
/// Thread-safe transactional sequence generator per store and document type.
/// Guarantees unique sequential invoice and document numbers.
/// </summary>
public class DocumentSequence : StoreScopedEntity
{
    public DocumentType DocumentType { get; set; }
    public string Prefix { get; set; } = string.Empty;
    public long LastNumber { get; set; }
}
