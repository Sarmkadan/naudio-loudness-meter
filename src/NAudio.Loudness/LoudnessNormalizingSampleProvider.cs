using System;
using NAudio.Wave;

namespace NAudio.Loudness;

/// <summary>
/// Applies a fixed loudness-normalization gain to a source, optionally limiting
/// the applied gain so the estimated true peak never exceeds a configurable ceiling.
/// This is a fixed-gain normalizer, suitable for two-pass workflows where the
/// required gain has been pre-calculated (e.g., using <see cref="LoudnessAnalysis"/>).
///
/// When a ceiling is specified, the provider uses predictive gain limiting (loudnorm‑style)
/// to calculate the maximum safe gain before applying it, with hard clipping as a final
/// fallback to ensure no samples exceed the ceiling.
/// </summary>
public sealed class LoudnessNormalizingSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly float _gain;
    private readonly float _ceilingLinear;
    private readonly bool _limit;
    private readonly float _maxGainLinear;
    private readonly double _truePeakCeilingDb;
    private long _clippedSampleCount;

    /// <param name="source">Audio to normalize.</param>
    /// <param name="gainDb">
    /// Fixed gain to apply, typically <c>targetLufs - measuredLufs</c>.
    /// If <paramref name="truePeakCeilingDb"/> is specified, this gain will be reduced if necessary to ensure
    /// the true peak does not exceed the ceiling.
    /// </param>
    /// <param name="truePeakCeilingDb">
    /// If non‑null, the applied gain is limited so that the estimated true peak
    /// never exceeds this level (in dBTP‑approximate dBFS terms).
    /// EBU R128 recommends -1 dBTP. When specified, the requested gain is
    /// reduced if necessary to prevent ceiling violations. This is a predictive
    /// approach (loudnorm‑style) that avoids the inter‑sample peak issues of
    /// applying excessive gain. Hard clipping is still applied as a final fallback.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is <c>null</c>.</exception>
    public LoudnessNormalizingSampleProvider(ISampleProvider source, double gainDb, double? truePeakCeilingDb = LoudnessConstants.DefaultTruePeakCeilingDbtp)
        : this(source, gainDb, truePeakCeilingDb, double.PositiveInfinity)
    {
    }

    /// <param name="source">Audio to normalize.</param>
    /// <param name="gainDb">
    /// Fixed gain to apply in dB. Positive values boost, negative values attenuate. The applied gain is reduced
    /// by the true-peak ceiling and by <paramref name="maxBoostDb"/>; <see cref="IsGainClamped"/> reports whether it was.
    /// </param>
    /// <param name="truePeakCeilingDb">
    /// If non‑null, the applied gain is limited so that the estimated true peak never exceeds this level in dBTP.
    /// </param>
    /// <param name="maxBoostDb">
    /// Largest boost in dB that may be applied, zero or greater. Use <see cref="double.PositiveInfinity"/> for no cap.
    /// Capping the boost stops near-silent input from being amplified into its noise floor.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBoostDb"/> is NaN or negative.</exception>
    public LoudnessNormalizingSampleProvider(ISampleProvider source, double gainDb, double? truePeakCeilingDb, double maxBoostDb)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (double.IsNaN(maxBoostDb) || maxBoostDb < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBoostDb), maxBoostDb, "Maximum boost must be zero or greater.");
        }

        _source = source;
        RequestedGainDb = gainDb;
        MaxBoostDb = maxBoostDb;
        _gain = (float)Math.Pow(10.0, gainDb / LoudnessConstants.DbPerAmplitudeDecade);
        _limit = truePeakCeilingDb.HasValue;
        _ceilingLinear = _limit ? (float)Math.Pow(10.0, truePeakCeilingDb!.Value / LoudnessConstants.DbPerAmplitudeDecade) : 1.0f;
        _truePeakCeilingDb = truePeakCeilingDb ?? LoudnessConstants.DefaultTruePeakCeilingDbtp;

        // Calculate maximum safe gain to respect the ceiling
        float ceilingLimitedGain = (_limit && gainDb > 0) ? CalculateMaxSafeGainLinear(gainDb) : _gain;
        float boostLimitedGain = (float)Math.Pow(10.0, maxBoostDb / LoudnessConstants.DbPerAmplitudeDecade);
        _maxGainLinear = Math.Min(ceilingLimitedGain, boostLimitedGain);
        IsGainClamped = _maxGainLinear < _gain;
    }

    /// <summary>
    /// Creates a provider that normalizes <paramref name="source"/> from its measured loudness to a named target preset.
    /// The gain is <c>preset.TargetLufs - analysis.IntegratedLufs</c>, limited by the preset's true-peak ceiling and by <paramref name="maxBoostDb"/>.
    /// </summary>
    /// <param name="source">Audio to normalize.</param>
    /// <param name="analysis">
    /// Measurement of <paramref name="source"/>. Silent input (negative infinity LUFS) requests unbounded gain,
    /// so the ceiling and <paramref name="maxBoostDb"/> set the result.
    /// </param>
    /// <param name="preset">The target to normalize to.</param>
    /// <param name="maxBoostDb">Largest boost in dB that may be applied, zero or greater. Defaults to <see cref="LoudnessConstants.DefaultMaxBoostDb"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/>, <paramref name="analysis"/> or <paramref name="preset"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="analysis"/> has a NaN integrated loudness.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBoostDb"/> is NaN or negative.</exception>
    public LoudnessNormalizingSampleProvider(ISampleProvider source, LoudnessAnalysis analysis, LoudnessTargetPreset preset, double maxBoostDb = LoudnessConstants.DefaultMaxBoostDb)
        : this(source, GainDbForPreset(analysis, preset), preset.TruePeakCeilingDbtp, maxBoostDb)
    {
    }

    /// <summary>
    /// Gets the gain in dB requested at construction, before the true-peak ceiling and boost cap are applied.
    /// Negative values denote attenuation.
    /// </summary>
    public double RequestedGainDb { get; }

    /// <summary>
    /// Gets the largest boost in dB this provider may apply. Positive infinity means no cap.
    /// </summary>
    public double MaxBoostDb { get; }

    /// <summary>
    /// Gets a value indicating whether the applied gain is smaller than <see cref="RequestedGainDb"/>,
    /// because the true-peak ceiling or <see cref="MaxBoostDb"/> reduced it.
    /// </summary>
    public bool IsGainClamped { get; }

    /// <summary>
    /// Gets the actual gain that will be applied after ceiling constraints.
    /// </summary>
    public float AppliedGainLinear => _maxGainLinear;

    /// <summary>
    /// Gets the actual gain in dB that will be applied after ceiling constraints.
    /// </summary>
    public double AppliedGainDb => LoudnessConstants.DbPerAmplitudeDecade * Math.Log10(_maxGainLinear);

    /// <summary>
    /// Gets the true‑peak ceiling in dBTP that is being enforced.
    /// </summary>
    public double TruePeakCeilingDb => _truePeakCeilingDb;

    /// <summary>
    /// Gets the number of samples that have been hard-clamped because the applied
    /// gain would otherwise have pushed them past the full-scale (or configured ceiling)
    /// limit. A non-zero value indicates the predictive gain limiting did not fully
    /// prevent overshoot for this material and audible clipping may have occurred.
    /// </summary>
    public long ClippedSampleCount => _clippedSampleCount;

    /// <inheritdoc />
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// Reads audio samples from the source, applies the calculated gain, and
    /// optionally clips the result to the true‑peak ceiling.
    /// </summary>
    /// <param name="buffer">The buffer to write samples into.</param>
    /// <param name="offset">The offset in <paramref name="buffer"/> at which to start writing.</param>
    /// <param name="count">The maximum number of samples to read.</param>
    /// <returns>The number of samples actually read.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="buffer"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="offset"/> or <paramref name="count"/> are negative,
    /// or when <paramref name="offset"/> + <paramref name="count"/> exceeds <paramref name="buffer"/> length.
    /// </exception>
    public int Read(float[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (offset + count > buffer.Length) throw new ArgumentOutOfRangeException(nameof(count));

        int read = _source.Read(buffer, offset, count);
        for (int i = 0; i < read; i++)
        {
            // Apply predictive‑limited gain
            float v = buffer[offset + i] * _maxGainLinear;

            // Hard clamp as a final safety measure: when a ceiling is configured, use it;
            // otherwise always fall back to full scale ([-1, 1]) so a positive gain can
            // never push samples beyond what the sample format can represent.
            float clampLimit = _limit ? _ceilingLinear : 1.0f;
            if (v > clampLimit)
            {
                v = clampLimit;
                _clippedSampleCount++;
            }
            else if (v < -clampLimit)
            {
                v = -clampLimit;
                _clippedSampleCount++;
            }

            buffer[offset + i] = v;
        }
        return read;
    }

    /// <summary>
    /// Returns the gain in dB needed to move a measured source to a preset's integrated loudness target.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="analysis"/> or <paramref name="preset"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="analysis"/> has a NaN integrated loudness.</exception>
    private static double GainDbForPreset(LoudnessAnalysis analysis, LoudnessTargetPreset preset)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(preset);
        if (double.IsNaN(analysis.IntegratedLufs))
        {
            throw new ArgumentException("Integrated loudness must not be NaN.", nameof(analysis));
        }

        return analysis.GainToReach(preset.TargetLufs);
    }

    /// <summary>
    /// Calculates the maximum safe gain (linear) that won't cause true peaks to exceed the ceiling.
    /// This implements a loudnorm‑style predictive limiting approach using conservative safety margins.
    /// </summary>
    /// <param name="requestedGainDb">The requested gain in dB.</param>
    /// <returns>The maximum safe gain in linear scale.</returns>
    private float CalculateMaxSafeGainLinear(double requestedGainDb)
    {
        // If requested gain is <= 0, no limiting needed
        if (requestedGainDb <= 0)
        {
            return _gain;
        }

        // Safety margin for inter‑sample peaks:
        // EBU R128 true peak can exceed sample peak by up to ~1.5 dB for complex signals
        double ceilingDb = Math.Log10(_ceilingLinear) * LoudnessConstants.DbPerAmplitudeDecade;
        double effectiveCeilingDb = ceilingDb - LoudnessConstants.NormalizationSafetyMarginDb;

        // Use a sample peak estimate of ConservativeSamplePeak (conservative for most audio)
        double maxSafeGainLinear = _ceilingLinear / LoudnessConstants.ConservativeSamplePeak;

        // Convert to dB and compare with requested gain
        double maxSafeGainDb = LoudnessConstants.DbPerAmplitudeDecade * Math.Log10(maxSafeGainLinear);

        // Apply the more restrictive of the two: requested gain or safety‑limited gain
        double actualMaxGainDb = Math.Min(requestedGainDb, maxSafeGainDb);

        // Ensure we never return a gain larger than requested (when ceiling is high or negative)
        actualMaxGainDb = Math.Min(requestedGainDb, actualMaxGainDb);

        return (float)Math.Pow(10.0, actualMaxGainDb / LoudnessConstants.DbPerAmplitudeDecade);
    }
}
