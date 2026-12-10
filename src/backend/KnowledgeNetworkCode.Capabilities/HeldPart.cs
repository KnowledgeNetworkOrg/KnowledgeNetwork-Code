namespace KnowledgeNetworkCode.Capabilities;

public sealed record HeldPart(
    bool Held,
    string Handle,
    int Size,
    int From,
    string Text,
    int? Next)
{
    public static HeldPart Of(string handle, string text, int from)
    {
        // A part is written inside an answer, where a quote mark can take six characters, so a
        // full PartLength of such text would not fit. The cut is the longest that still fits.
        var least = 0;
        var most = Math.Min(HeldResults.PartLength, text.Length - from);
        var best = Candidate(handle, text, from, 0);

        while (least <= most)
        {
            var middle = least + ((most - least) / 2);
            var candidate = Candidate(handle, text, from, middle);

            if (CommandAnswer.Of(candidate).Json().Length <= HeldResults.Limit)
            {
                best = candidate;
                least = middle + 1;
            }
            else
            {
                most = middle - 1;
            }
        }

        return best;
    }

    private static HeldPart Candidate(string handle, string text, int from, int length)
    {
        var next = from + length < text.Length ? from + length : (int?)null;

        return new HeldPart(true, handle, text.Length, from, text.Substring(from, length), next);
    }
}
