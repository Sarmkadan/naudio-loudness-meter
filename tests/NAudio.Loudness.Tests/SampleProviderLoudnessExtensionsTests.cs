using Xunit;

namespace NAudio.Loudness.Tests;

public class SampleProviderLoudnessExtensionsTests
{
    private const int Fs = 48000;

    [Fact]
    public void MeasureLoudness_TonePlusTrailingSilence_MomentaryMaxKeepsToneLevel()
    {
        // Full-scale mono 1 kHz sine is -3.01 LUFS, so this amplitude gives about -20 LUFS.
        double amplitude = Math.Pow(10.0, (-20.0 + 3.01) / 20.0);
        var tone = SignalGenerator.Sine(1000, amplitude, Fs, 5, 1);
        var silence = SignalGenerator.Silence(Fs, 5, 1);
        var signal = tone.Concat(silence).ToArray();

        var analysis = new ArraySampleProvider(signal, Fs, 1).MeasureLoudness();

        Assert.True(double.IsFinite(analysis.MomentaryMax), $"Expected finite MomentaryMax, got {analysis.MomentaryMax}");
        Assert.InRange(analysis.MomentaryMax, -20.5, -19.5);
        Assert.InRange(analysis.ShortTermMax, -20.5, -19.5);
    }
}
