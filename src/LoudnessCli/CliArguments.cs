using System.Globalization;

/// <summary>
/// Culture-independent parsing of numeric and preset command-line arguments.
/// Numbers always use '.' as the decimal separator, so "-23.5" means the same on every machine.
/// </summary>
internal static class CliArguments
{
    /// <summary>
    /// Parses a plain decimal number (optional sign, decimal point, exponent, surrounding whitespace).
    /// Rejects NaN and infinities, including the "Infinity"/"NaN" spellings that .NET otherwise accepts.
    /// </summary>
    public static bool TryParseFinite(string text, out double value)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    /// <summary>
    /// Maps a target preset (spotify, youtube, ebu, podcast; case-insensitive) to its integrated LUFS,
    /// or parses an explicit finite LUFS value otherwise.
    /// </summary>
    public static bool TryParseTarget(string text, out double targetLufs)
    {
        switch (text.ToLowerInvariant())
        {
            case "spotify":
            case "youtube":
                targetLufs = -14.0;
                return true;
            case "ebu":
                targetLufs = -23.0;
                return true;
            case "podcast":
                targetLufs = -16.0;
                return true;
            default:
                return TryParseFinite(text, out targetLufs);
        }
    }
}
