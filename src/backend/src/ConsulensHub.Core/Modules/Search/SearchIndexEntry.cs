using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ConsulensHub.Core.Modules.Search;

/// <summary>
/// One searchable item of the global search (REQ-HUB-002, DATABASE_SCHEMA B.6). A local copy of a few fields,
/// rebuilt every 5 minutes from `hub.CustomerSearch`, so typing never queries the Platform.
/// </summary>
public sealed class SearchIndexEntry
{
    public string EntityType { get; private set; } = "";
    public string EntityId { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Subtitle { get; private set; }
    /// <summary>Lower case, no accents, plus digits-only variants (phone numbers): see <see cref="SearchText"/>.</summary>
    public string SearchText { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }

    private SearchIndexEntry() { }

    internal static SearchIndexEntry Create(string entityType, string entityId, string title, string? subtitle, string searchText, DateTimeOffset now) =>
        new() { EntityType = entityType, EntityId = entityId, Title = title, Subtitle = subtitle, SearchText = searchText, UpdatedAt = now };

    /// <summary>True when something shown or searched changed.</summary>
    internal bool Update(string title, string? subtitle, string searchText, DateTimeOffset now)
    {
        if (Title == title && Subtitle == subtitle && SearchText == searchText) return false;
        (Title, Subtitle, SearchText, UpdatedAt) = (title, subtitle, searchText, now);
        return true;
    }
}

internal sealed class SearchIndexEntryConfiguration : IEntityTypeConfiguration<SearchIndexEntry>
{
    public void Configure(EntityTypeBuilder<SearchIndexEntry> builder)
    {
        builder.ToTable("SearchIndex");
        builder.HasKey(x => new { x.EntityType, x.EntityId });
        builder.Property(x => x.EntityType).HasMaxLength(30);
        builder.Property(x => x.EntityId).HasMaxLength(64);
        builder.Property(x => x.Title).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Subtitle).HasMaxLength(300);
        builder.Property(x => x.SearchText).HasMaxLength(2000).IsRequired();
    }
}
