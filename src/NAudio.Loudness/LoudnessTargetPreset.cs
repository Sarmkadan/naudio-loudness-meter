using System;

namespace NAudio.Loudness;

/// <summary>
/// A named integrated-loudness and true-peak target used to derive a normalization gain.
/// </summary>
public sealed record LoudnessTargetPreset
{
    /// <summary>EBU R 128 broadcast programme target: -23 LUFS integrated with a -1 dBTP true-peak ceiling.</summary>
    public static LoudnessTargetPreset EbuR128Broadcast { get; } = new("EBU R128 broadcast", -23.0, -1.0);

    /// <summary>Spotify playback target: -14 LUFS integrated with a -1 dBTP true-peak ceiling.</summary>
    public static LoudnessTargetPreset Spotify { get; } = new("Spotify", -14.0, -1.0);

    /// <summary>YouTube playback target: -14 LUFS integrated with a -1 dBTP true-peak ceiling.</summary>
    public static LoudnessTargetPreset YouTube { get; } = new("YouTube", -14.0, -1.0);

    /// <summary>Podcast target: -16 LUFS integrated with a -1.5 dBTP true-peak ceiling.</summary>
    public static LoudnessTargetPreset Podcast { get; } = new("Podcast", -16.0, -1.5);

    /// <summary>
    /// Initializes a new instance of <see cref="LoudnessTargetPreset"/>.
    /// </summary>
    /// <param name="name">Human-readable label, used in logs. Cannot be null, empty or white space.</param>
    /// <param name="targetLufs">Integrated loudness target in LUFS. Must be finite.</param>
    /// <param name="truePeakCeilingDbtp">True-peak ceiling in dBTP. Must be finite and not greater than 0.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null, empty or white space.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="targetLufs"/> is not finite, or <paramref name="truePeakCeilingDbtp"/> is not finite or is greater than 0.
    /// </exception>
    public LoudnessTargetPreset(string name, double targetLufs, double truePeakCeilingDbtp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!double.IsFinite(targetLufs))
        {
            throw new ArgumentOutOfRangeException(nameof(targetLufs), targetLufs, "Target loudness must be finite.");
        }

        if (!double.IsFinite(truePeakCeilingDbtp) || truePeakCeilingDbtp > 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(truePeakCeilingDbtp), truePeakCeilingDbtp,
                "True-peak ceiling must be finite and not greater than 0 dBTP.");
        }

        Name = name;
        TargetLufs = targetLufs;
        TruePeakCeilingDbtp = truePeakCeilingDbtp;
    }

    /// <summary>
    /// Gets the human-readable label of the target, used in logs.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the integrated loudness target in LUFS.
    /// </summary>
    public double TargetLufs { get; }

    /// <summary>
    /// Gets the true-peak ceiling in dBTP. It is zero or negative.
    /// </summary>
    public double TruePeakCeilingDbtp { get; }
}
