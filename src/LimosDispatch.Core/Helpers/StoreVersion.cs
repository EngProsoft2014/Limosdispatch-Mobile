namespace LimosDispatch.Core.Helpers;

public static class StoreVersion
{
    // Store marketing versions are numeric, not lexicographic (1.10 is newer than 1.9).
    public static bool IsNewer(string? available, string? installed)
    {
        static int[]? Parts(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var pieces = value.Trim().Split('.');
            if (pieces.Length > 4) return null;
            var result = new int[4];
            for (var i = 0; i < pieces.Length; i++)
                if (!int.TryParse(pieces[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out result[i])) return null;
            return result;
        }
        var next = Parts(available); var current = Parts(installed);
        if (next is null || current is null) return false;
        for (var i = 0; i < 4; i++)
            if (next[i] != current[i]) return next[i] > current[i];
        return false;
    }
}
