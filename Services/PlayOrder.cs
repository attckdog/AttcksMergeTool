namespace AttcksMergeTool.Services;

/// <summary>Works out which video Next, Previous or the end of a video leads to.</summary>
public static class PlayOrder
{
    /// <summary>
    /// The position to play after <paramref name="current"/>, going <paramref name="step"/> at a
    /// time past any that are not <paramref name="playable"/>, or null when there is none.
    /// </summary>
    /// <param name="current">The position playing now, or -1 for none, which starts from the top.</param>
    /// <param name="repeat">Whether going forward off the end starts again from the top.</param>
    public static int? Next(int current, int count, int step, bool repeat, Func<int, bool> playable) {
        int next = current < 0 ? 0 : current + step;

        // Each position is tried once at most, so a list with nothing playable comes to an end.
        for (int tried = 0; tried < count; tried++, next += step) {
            if (next >= count && step > 0 && repeat) next = 0;
            if (next < 0 || next >= count) return null;
            if (playable(next)) return next;
        }

        return null;
    }
}
