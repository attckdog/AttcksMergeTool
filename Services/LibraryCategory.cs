namespace AttcksMergeTool.Services;

public enum LibraryCategoryKind
{
    All,
    Favorites,
    RecentlyAdded,
    FlaggedForDelete,
    Playlist,
    Tag,
    Author
}

/// <summary>One of the things down the side of the library: every video, a playlist, a tag, an author and so on.</summary>
/// <param name="Name">Which playlist, tag or author; empty for the others.</param>
public sealed record LibraryCategory(LibraryCategoryKind Kind, string Name = "")
{
    /// <summary>How many days back "Recently added" goes.</summary>
    public const int RecentDays = 30;

    public static readonly LibraryCategory All = new(LibraryCategoryKind.All);
    public static readonly LibraryCategory Favorites = new(LibraryCategoryKind.Favorites);
    public static readonly LibraryCategory RecentlyAdded = new(LibraryCategoryKind.RecentlyAdded);
    public static readonly LibraryCategory FlaggedForDelete = new(LibraryCategoryKind.FlaggedForDelete);

    public string Title => Kind switch {
        LibraryCategoryKind.All => "All Videos",
        LibraryCategoryKind.Favorites => "Favorites",
        LibraryCategoryKind.RecentlyAdded => "Recently Added",
        LibraryCategoryKind.FlaggedForDelete => "Flagged for Delete",
        _ => Name
    };

    public bool Is(LibraryCategory other) => Kind == other.Kind && string.Equals(Name ?? "", other.Name ?? "", StringComparison.OrdinalIgnoreCase);
}
