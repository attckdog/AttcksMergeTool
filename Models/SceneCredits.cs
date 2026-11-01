namespace AttcksMergeTool.Models;

/// <summary>Who one injected voice clip is credited to.</summary>
/// <param name="Performer">
/// The performer as the pack asks them to be credited ("@handle"), or <c>null</c> when the clip
/// could not be traced to a known performer and only its <paramref name="Source"/> is credited.
/// </param>
/// <param name="Source">The pack the clip came from.</param>
public sealed record VoiceClipCredit(string? Performer, string Source);

/// <summary>
/// Everyone one scene of the merge owes credit to: whoever made its funscripts and appears in
/// it, as the scripts' own metadata names them, and the performers of any voice clips injected
/// into it.
/// </summary>
/// <param name="Creators">The scene's script authors, from the funscripts' <c>creator</c> field.</param>
/// <param name="Performers">The people in the scene, from the funscripts' <c>performers</c> field.</param>
public sealed record SceneCredits(string SceneName, IReadOnlyList<string> Creators, IReadOnlyList<string> Performers)
{
    /// <summary>The clips mixed into the scene's audio, one entry per clip placed.</summary>
    public IReadOnlyList<VoiceClipCredit> Voices { get; init; } = [];

    /// <summary>
    /// The credit lines shown under the scene's name, empty when there is nobody to credit.
    /// </summary>
    /// <remarks>
    /// Voice clips are grouped by pack and always described as a voice pack, which is how the
    /// OpenNSFW pack's terms ask for its performers to be credited. A clip that could not be
    /// traced to a performer still credits the pack it came from.
    /// </remarks>
    public IReadOnlyList<string> Lines {
        get {
            var lines = new List<string>();

            if (Creators.Count > 0) lines.Add("Script: " + string.Join(", ", Creators));
            if (Performers.Count > 0) lines.Add("Performers: " + string.Join(", ", Performers));

            foreach (IGrouping<string, VoiceClipCredit> pack in Voices.GroupBy(voice => voice.Source, StringComparer.OrdinalIgnoreCase)) {
                List<string> performers = [.. pack.Select(voice => voice.Performer)
                    .OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)];

                lines.Add(performers.Count > 0
                    ? $"Voice Pack: {string.Join(", ", performers)} ({pack.Key})"
                    : $"Audio: {pack.Key}");
            }

            return lines;
        }
    }

    public bool HasAny => Creators.Count > 0 || Performers.Count > 0 || Voices.Count > 0;
}
