using System;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NAudio.Loudness;

/// <summary>Convenience helpers for measuring and normalizing <see cref="ISampleProvider"/>.</summary>
public static class SampleProviderLoudnessExtensions
{
    /// <summary>
    /// Reads the provider to the end and returns integrated loudness, LRA and
    /// true-peak. The provider is consumed; wrap it if you need it afterwards.
    /// </summary>
    /// <param name="source">The sample provider to measure. Cannot be <see langword="null"/>.</param>
    /// <param name="bufferFrames">Buffer size in frames per channel. Must be positive. Reads larger than one 100 ms sub-block are split internally.</param>
    /// <param name="progress">
    /// Optional receiver for the fraction of the source consumed, from 0 to 1, reported after each read.
    /// Only reported when <paramref name="source"/> is a <see cref="WaveStream"/> with a positive length; otherwise nothing is reported.
    /// </param>
    /// <returns>
    /// A <see cref="LoudnessAnalysis"/> containing the measured loudness metrics. <c>MomentaryMax</c> and <c>ShortTermMax</c>
    /// are the highest 400 ms and 3 s values seen during the whole source, sampled every 100 ms, not the value at the end.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="source"/> has a channel count outside 1 to <see cref="LoudnessConstants.MaxStreamChannels"/>
    /// or a sample rate outside <see cref="LoudnessConstants.MinSampleRate"/> to <see cref="LoudnessConstants.MaxSampleRate"/>,
    /// or <paramref name="bufferFrames"/> is not positive.
    /// </exception>
    public static LoudnessAnalysis MeasureLoudness(this ISampleProvider source, int bufferFrames = 4096, IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureSupportedFormat(source, nameof(source));
        if (bufferFrames <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferFrames), bufferFrames, "Buffer frames must be positive.");
        }

        int channels = source.WaveFormat.Channels;
        int sampleRate = source.WaveFormat.SampleRate;
        var meter = new LoudnessMeter(sampleRate, channels);
        var peak = new TruePeakMeter(channels, sampleRate);

        // The momentary and short-term windows only change when a 100 ms sub-block completes.
        // Feeding at most one sub-block per step and sampling after each step catches every
        // value the window passes through, so a fade-out at the end cannot hide the maximum.
        int maxStepFrames = Math.Max(1, sampleRate / 10);
        double momentaryMax = double.NegativeInfinity;
        double shortTermMax = double.NegativeInfinity;

        var buffer = new float[bufferFrames * channels];
        var waveStream = source as WaveStream;
        long totalBytes = waveStream?.Length ?? 0;
        long consumedBytes = 0;

        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int offset = 0; offset < read; offset += maxStepFrames * channels)
            {
                int count = Math.Min(maxStepFrames * channels, read - offset);
                var span = buffer.AsSpan(offset, count);
                meter.AddSamples(span);
                peak.AddSamples(span);

                momentaryMax = Math.Max(momentaryMax, meter.MomentaryLufs);
                shortTermMax = Math.Max(shortTermMax, meter.ShortTermLufs);
            }

            if (progress is not null && totalBytes > 0)
            {
                consumedBytes += (long)read * sizeof(float);
                progress.Report(Math.Min(1.0, (double)consumedBytes / totalBytes));
            }
        }

        return new LoudnessAnalysis(
            meter.IntegratedLufs,
            meter.LoudnessRange,
            peak.TruePeakDb,
            peak.SamplePeakDb,
            momentaryMax,
            shortTermMax,
            meter.TotalBlockCount,
            meter.GatedBlockCount);
    }

    /// <summary>
    /// Returns only the integrated loudness (LUFS) of the source. This is a thin wrapper
    /// around <see cref="MeasureLoudness"/> that extracts the <c>IntegratedLufs</c> value.
    /// </summary>
    /// <param name="source">The sample provider to measure.</param>
    /// <param name="bufferFrames">Buffer size in frames per channel. Must be positive.</param>
    /// <returns>The integrated loudness in LUFS.</returns>
    public static double GetIntegratedLoudness(this ISampleProvider source, int bufferFrames = 4096)
    {
        // Re‑use the full measurement logic and just return the integrated value.
        return source.MeasureLoudness(bufferFrames).IntegratedLufs;
    }

    /// <summary>
    /// Creates a two-pass normalizer. The provided <paramref name="sourceFactory"/>
    /// is called twice: once to measure, then again to apply the calculated gain.
    /// </summary>
    /// <param name="sourceFactory">A factory to create the source provider (must support rewinding/re-opening).</param>
    /// <param name="targetLufs">The target integrated loudness in LUFS.</param>
    /// <param name="truePeakCeilingDb">The optional true-peak ceiling in dBTP.</param>
    /// <returns>A normalized <see cref="ISampleProvider"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sourceFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The provided source has a channel count outside 1 to <see cref="LoudnessConstants.MaxStreamChannels"/>
    /// or a sample rate outside the supported range.
    /// </exception>
    public static ISampleProvider NormalizeLoudnessTwoPass(this Func<ISampleProvider> sourceFactory, double targetLufs, double? truePeakCeilingDb = LoudnessConstants.DefaultTruePeakCeilingDbtp, bool validateSource = true)
    {
        ArgumentNullException.ThrowIfNull(sourceFactory);

        var source = sourceFactory();
        EnsureSupportedFormat(source, nameof(sourceFactory));

        var analysis = source.MeasureLoudness();

        var source2 = sourceFactory();
        if (source2.WaveFormat.Channels != source.WaveFormat.Channels)
        {
            throw new ArgumentException("Source providers must have the same channel count.", nameof(sourceFactory));
        }
        if (source2.WaveFormat.Encoding != source.WaveFormat.Encoding)
        {
            throw new ArgumentException("Source providers must have the same encoding.", nameof(sourceFactory));
        }

        return new LoudnessNormalizingSampleProvider(source2, analysis.GainToReach(targetLufs), truePeakCeilingDb);
    }

    /// <summary>
    /// Creates a one-pass adaptive normalizer.
    /// </summary>
    /// <param name="source">The source provider to normalize.</param>
    /// <param name="targetLufs">The target integrated loudness in LUFS.</param>
    /// <param name="truePeakCeilingDb">The optional true-peak ceiling in dBTP.</param>
    /// <returns>A normalized <see cref="ISampleProvider"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="source"/> has a channel count outside 1 to <see cref="LoudnessConstants.MaxStreamChannels"/>
    /// or a sample rate outside the supported range.
    /// </exception>
    public static ISampleProvider NormalizeLoudnessAdaptive(this ISampleProvider source, double targetLufs, double? truePeakCeilingDb = LoudnessConstants.DefaultTruePeakCeilingDbtp)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureSupportedFormat(source, nameof(source));

        return new OnePassAdaptiveLoudnessNormalizingSampleProvider(source, targetLufs, truePeakCeilingDb);
    }

    /// <summary>
    /// Applies a constant gain (in dB) to the source provider.
    /// </summary>
    /// <param name="source">The source provider to which the gain will be applied.</param>
    /// <param name="gainDb">Gain in decibels. Positive values increase level, negative values attenuate.</param>
    /// <returns>A new <see cref="ISampleProvider"/> that outputs the source samples with the specified gain applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    public static ISampleProvider WithGainDb(this ISampleProvider source, double gainDb)
    {
        ArgumentNullException.ThrowIfNull(source);
        // Convert dB gain to linear amplitude factor.
        double linearGain = Math.Pow(10.0, gainDb / LoudnessConstants.DbPerAmplitudeDecade);
        var volumeProvider = new VolumeSampleProvider(source) { Volume = (float)linearGain };
        return volumeProvider;
    }

    // The format comes from the provider, which may be untrusted. Its channel count and
    // sample rate size meters and buffers, so they are bounded before anything is allocated.
    private static void EnsureSupportedFormat(ISampleProvider source, string paramName)
    {
        LoudnessConstants.EnsureSupportedStreamChannelCount(source.WaveFormat.Channels, paramName);
        LoudnessConstants.EnsureSupportedSampleRate(source.WaveFormat.SampleRate, paramName);
    }
}
