using Xunit;

namespace NAudio.Loudness.Tests;

/// <summary>
/// Behaviour of a <see cref="LoudnessMeter"/> built from <see cref="LoudnessMeterOptions"/>:
/// window-to-sub-block conversion, gate pass-through and equivalence with the legacy constructor.
/// </summary>
public class LoudnessMeterOptionsConstructorTests
{
    private const int SampleRate = 48000;
    private const int Channels = 2;

    // 100 ms sub-block at 48 kHz, as used by LoudnessMeter.
    private const int SubBlockFrames = 4800;

    private const double SineFrequency = 1000.0;

    // Stereo with identical channels: LUFS of a 1 kHz sine is 20*log10(amplitude) (K-weighting
    // is ~0 dB at 1 kHz and the two channels add +3.01 dB to the mono -3.01 dB full-scale reference).
    private static double StereoSineLufs(double amplitude) => 20.0 * Math.Log10(amplitude);

    private static float[] StereoSine(double amplitude, double seconds) =>
        SignalGenerator.Sine(SineFrequency, amplitude, SampleRate, seconds, Channels);

    private static LoudnessMeter MeterWithMomentaryMs(int momentaryMs) =>
        new(new LoudnessMeterOptions
        {
            SampleRate = SampleRate,
            Channels = Channels,
            MomentaryWindowMs = momentaryMs,
            ShortTermWindowMs = Math.Max(3000, momentaryMs),
        });

    [Fact]
    public void OptionsMeter_MomentaryWindow1000Ms_IsSilentUntilTenSubBlocksAndThenSteady()
    {
        const double amplitude = 0.5;
        var meter = new LoudnessMeter(new LoudnessMeterOptions
        {
            SampleRate = SampleRate,
            Channels = Channels,
            MomentaryWindowMs = 1000,
        });
        var signal = StereoSine(amplitude, 2.0);

        // Nine complete sub-blocks: the 1000 ms window (10 sub-blocks) is not yet full.
        int nineSubBlockSamples = 9 * SubBlockFrames * Channels;
        meter.AddSamples(signal.AsSpan(0, nineSubBlockSamples));
        Assert.Equal(double.NegativeInfinity, meter.MomentaryLufs);

        // The tenth sub-block completes the window.
        meter.AddSamples(signal.AsSpan(nineSubBlockSamples, SubBlockFrames * Channels));
        Assert.InRange(meter.MomentaryLufs, StereoSineLufs(amplitude) - 0.1, StereoSineLufs(amplitude) + 0.1);
    }

    [Theory]
    [InlineData(149, 1)]
    [InlineData(150, 2)]
    public void OptionsMeter_WindowMs_RoundsToNearestSubBlock(int windowMs, int expectedSubBlocks)
    {
        var meter = MeterWithMomentaryMs(windowMs);
        var signal = StereoSine(0.5, 1.0);

        // Feed one sub-block at a time and find the first one after which the momentary value is measurable.
        int subBlocksFed = 0;
        while (double.IsNegativeInfinity(meter.MomentaryLufs))
        {
            meter.AddSamples(signal.AsSpan(subBlocksFed * SubBlockFrames * Channels, SubBlockFrames * Channels));
            subBlocksFed++;
        }

        Assert.Equal(expectedSubBlocks, subBlocksFed);
    }

    [Fact]
    public void OptionsMeter_Window250Ms_RoundsToTwoSubBlocks_BecauseMathRoundIsBankers()
    {
        // Math.Round defaults to banker's rounding (to even), so 250 ms / 100 ms = 2.5 -> 2, not 3.
        // If this assertion fails, Math.Round or the window conversion in LoudnessMeter has changed.
        Assert.Equal(2, Math.Round(2.5));

        var meter = MeterWithMomentaryMs(250);
        var signal = StereoSine(0.5, 1.0);

        meter.AddSamples(signal.AsSpan(0, SubBlockFrames * Channels));
        Assert.Equal(double.NegativeInfinity, meter.MomentaryLufs);

        meter.AddSamples(signal.AsSpan(SubBlockFrames * Channels, SubBlockFrames * Channels));
        Assert.True(double.IsFinite(meter.MomentaryLufs));
    }

    [Fact]
    public void OptionsMeter_CustomAbsoluteGate_ExcludesQuietSectionFromIntegratedAndGatedCount()
    {
        // 20 s at about -60 LUFS followed by 1 s at about -40 LUFS.
        // Default -70 LUFS absolute gate keeps the quiet section, and the relative gate (-10 LU)
        // below the energy mean still keeps it. With a -50 LUFS absolute gate it must be dropped.
        const double quietAmplitude = 0.001;  // 20*log10(0.001) = -60 LUFS
        const double loudAmplitude = 0.01;    // 20*log10(0.01)  = -40 LUFS
        var quiet = StereoSine(quietAmplitude, 20.0);
        var loud = StereoSine(loudAmplitude, 1.0);
        var signal = new float[quiet.Length + loud.Length];
        quiet.CopyTo(signal, 0);
        loud.CopyTo(signal, quiet.Length);

        var defaultMeter = new LoudnessMeter(new LoudnessMeterOptions { SampleRate = SampleRate, Channels = Channels });
        defaultMeter.AddSamples(signal);

        var gatedMeter = new LoudnessMeter(new LoudnessMeterOptions
        {
            SampleRate = SampleRate,
            Channels = Channels,
            AbsoluteGateLufs = -50.0,
        });
        gatedMeter.AddSamples(signal);

        Assert.True(defaultMeter.GatedBlockCount > gatedMeter.GatedBlockCount);
        // Only the loud section survives the -50 LUFS absolute gate, so the integrated value
        // sits near the loud section's level. The 1 LU tolerance covers the 400 ms gating blocks
        // that straddle the quiet-to-loud boundary: they are partly quiet and still clear -50 LUFS.
        Assert.InRange(gatedMeter.IntegratedLufs, StereoSineLufs(loudAmplitude) - 1.0, StereoSineLufs(loudAmplitude) + 1.0);
        Assert.True(defaultMeter.IntegratedLufs < gatedMeter.IntegratedLufs - 5.0);
    }

    [Fact]
    public void OptionsMeter_DefaultOptions_IntegratedLufsIsBitIdenticalToLegacyConstructor()
    {
        var signal = StereoSine(0.1, 5.0);

        var legacy = new LoudnessMeter(SampleRate, Channels);
        legacy.AddSamples(signal);

        var fromOptions = new LoudnessMeter(new LoudnessMeterOptions { SampleRate = SampleRate, Channels = Channels });
        fromOptions.AddSamples(signal);

        Assert.Equal(BitConverter.DoubleToInt64Bits(legacy.IntegratedLufs),
                     BitConverter.DoubleToInt64Bits(fromOptions.IntegratedLufs));
        Assert.True(double.IsFinite(fromOptions.IntegratedLufs));
    }

    [Fact]
    public void OptionsMeter_ResetInMiddleOfSubBlock_ThenRefeedMatchesFreshMeter()
    {
        var options = new LoudnessMeterOptions { SampleRate = SampleRate, Channels = Channels };
        var signal = StereoSine(0.2, 3.0);

        // Contaminate with 2.5 sub-blocks so the reset lands mid-sub-block with a partial sum.
        var contaminated = new LoudnessMeter(options);
        contaminated.AddSamples(StereoSine(0.9, 0.25));
        contaminated.Reset();
        contaminated.AddSamples(signal);

        var fresh = new LoudnessMeter(options);
        fresh.AddSamples(signal);

        Assert.Equal(BitConverter.DoubleToInt64Bits(fresh.IntegratedLufs),
                     BitConverter.DoubleToInt64Bits(contaminated.IntegratedLufs));
        Assert.Equal(BitConverter.DoubleToInt64Bits(fresh.MomentaryLufs),
                     BitConverter.DoubleToInt64Bits(contaminated.MomentaryLufs));
        Assert.Equal(BitConverter.DoubleToInt64Bits(fresh.ShortTermLufs),
                     BitConverter.DoubleToInt64Bits(contaminated.ShortTermLufs));
        Assert.Equal(fresh.GatedBlockCount, contaminated.GatedBlockCount);
        Assert.Equal(fresh.TotalBlockCount, contaminated.TotalBlockCount);
    }
}
