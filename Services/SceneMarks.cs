using System.Globalization;
using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>A place in a scene to jump to: a chapter, or a bookmark, which has no end of its own.</summary>
/// <param name="Name">Its name, or empty when it was not given one.</param>
/// <param name="EndMs">Where a chapter ends, or null.</param>
public sealed record SceneMark(string Name, int StartMs, int? EndMs = null, bool IsBookmark = false);

/// <summary>
/// The chapters and bookmarks of a video and its script, read from the forms they come in and put
/// into one list to move through.
/// </summary>
public static class SceneMarks
{
    /// <summary>
    /// Marks closer than this are one place. A merged video and its script both name the same scenes,
    /// and the two can be a few frames apart.
    /// </summary>
    public const int SamePlaceMs = 1000;

    /// <summary>How far short of a mark still counts as on it, as a seek can land a few frames early.</summary>
    public const int ReachedMs = 250;

    /// <summary>
    /// The chapters and bookmarks written in <paramref name="script"/>: those OpenFunscripter keeps
    /// in the metadata, with times as text, and the plain list a merge writes, in milliseconds.
    /// An entry that makes no sense is left out.
    /// </summary>
    public static IReadOnlyList<SceneMark> Of(Funscript script) {
        var marks = new List<SceneMark>();

        foreach (JsonElement entry in Entries(script.Metadata?.Chapters)) {
            if (TimeOf(entry, "startTime") is not { } start) continue;

            int? end = TimeOf(entry, "endTime");
            marks.Add(new SceneMark(NameOf(entry), start, end > start ? end : null));
        }

        foreach (JsonElement entry in Entries(script.Metadata?.Bookmarks)) {
            if (TimeOf(entry, "time") is { } time) marks.Add(new SceneMark(NameOf(entry), time, IsBookmark: true));
        }

        foreach (Bookmark bookmark in script.Bookmarks ?? []) {
            if (bookmark is { Time: >= 0 }) marks.Add(new SceneMark(bookmark.Name?.Trim() ?? string.Empty, bookmark.Time, IsBookmark: true));
        }

        return marks;
    }

    /// <summary>The chapters in what ffprobe printed for a video as JSON.</summary>
    public static IReadOnlyList<SceneMark> OfProbe(string json) {
        try {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("chapters", out JsonElement chapters)) return [];

            var marks = new List<SceneMark>();

            foreach (JsonElement chapter in Entries(chapters)) {
                if (TimeOf(chapter, "start_time") is not { } start) continue;

                int? end = TimeOf(chapter, "end_time");
                string name = chapter.TryGetProperty("tags", out JsonElement tags) && tags.ValueKind == JsonValueKind.Object ? NameOf(tags, "title") : string.Empty;
                marks.Add(new SceneMark(name, start, end > start ? end : null));
            }

            return marks;
        } catch (JsonException) {
            return [];
        }
    }

    /// <summary>
    /// Every mark in time order, each place once and all of them named. Where several mark the same
    /// place, a chapter is kept over a bookmark, and a real name over none or a numbered one.
    /// </summary>
    /// <param name="durationMs">The video's length, beyond which a mark leads nowhere; 0 when not known.</param>
    public static IReadOnlyList<SceneMark> Combine(IEnumerable<SceneMark> video, IEnumerable<SceneMark> script, long durationMs = 0) {
        var places = new List<SceneMark>();

        foreach (SceneMark mark in script.Concat(video).OrderBy(mark => mark.StartMs)) {
            if (durationMs > 0 && mark.StartMs >= durationMs) continue;

            if (places.Count == 0 || mark.StartMs - places[^1].StartMs >= SamePlaceMs) {
                places.Add(mark);
                continue;
            }

            SceneMark there = places[^1];
            SceneMark kept = there.IsBookmark && !mark.IsBookmark ? mark : there;
            SceneMark other = ReferenceEquals(kept, there) ? mark : there;

            places[^1] = IsNamed(kept) || !IsNamed(other) ? kept : kept with { Name = other.Name };
        }

        // One chapter for the whole video is only its title again.
        if (places is [{ StartMs: < SamePlaceMs }]) return [];

        int chapters = 0, bookmarks = 0;

        return [.. places.Select(place => {
            int number = place.IsBookmark ? ++bookmarks : ++chapters;
            return place.Name.Length > 0 ? place : place with { Name = $"{(place.IsBookmark ? "Bookmark" : "Chapter")} {number}" };
        })];
    }

    /// <summary>
    /// The mark that <paramref name="ms"/> is in, as an index, or -1. A bookmark lasts until the next
    /// mark, but within a chapter it is the chapter that counts.
    /// </summary>
    public static int At(IReadOnlyList<SceneMark> marks, long ms) {
        int bookmark = -1;

        for (int i = marks.Count - 1; i >= 0; i--) {
            if (marks[i].StartMs > ms + ReachedMs) continue;

            if (marks[i].IsBookmark) {
                if (bookmark < 0) bookmark = i;
            } else if (marks[i].EndMs is not { } end || ms < end) {
                return i;
            }
        }

        return bookmark;
    }

    /// <summary>The first mark after <paramref name="ms"/>, or null.</summary>
    public static SceneMark? Next(IReadOnlyList<SceneMark> marks, long ms) => marks.FirstOrDefault(mark => mark.StartMs > ms + ReachedMs);

    /// <summary>
    /// The last mark before <paramref name="ms"/>, or null. One only just passed is skipped, so that
    /// pressing the key again goes further back rather than to the same place.
    /// </summary>
    public static SceneMark? Previous(IReadOnlyList<SceneMark> marks, long ms, int justPassedMs = 3000) =>
        marks.LastOrDefault(mark => mark.StartMs < ms - justPassedMs);

    /// <summary>Whether the name says more than "Chapter 01".</summary>
    private static bool IsNamed(SceneMark mark) {
        ReadOnlySpan<char> name = mark.Name;

        foreach (string plain in new[] { "Chapter", "Bookmark" }) {
            if (name.StartsWith(plain, StringComparison.OrdinalIgnoreCase)) name = name[plain.Length..].Trim();
        }

        return name.IndexOfAnyExceptInRange('0', '9') >= 0;
    }

    private static IEnumerable<JsonElement> Entries(JsonElement? list) =>
        list is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.Object) : [];

    private static string NameOf(JsonElement entry, string property = "name") =>
        entry.TryGetProperty(property, out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString()!.Trim() : string.Empty;

    /// <summary>A time written as "00:01:23.456" or in seconds, both as text, or as a number of milliseconds.</summary>
    private static int? TimeOf(JsonElement entry, string property) {
        if (!entry.TryGetProperty(property, out JsonElement value)) return null;

        return value.ValueKind switch {
            JsonValueKind.Number when value.TryGetDouble(out double ms) => Whole(ms),
            JsonValueKind.String => ParseTime(value.GetString()!),
            _ => null
        };
    }

    /// <summary>"1:02:03.456", "02:03.456" or "123.456" in milliseconds, or null.</summary>
    public static int? ParseTime(string text) {
        double seconds = 0;
        string[] parts = text.Trim().Split(':');
        if (parts.Length > 3) return null;

        foreach (string part in parts) {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)) return null;
            seconds = (seconds * 60) + value;
        }

        return Whole(seconds * 1000);
    }

    private static int? Whole(double ms) => ms is >= 0 and <= int.MaxValue ? (int)Math.Round(ms) : null;
}
