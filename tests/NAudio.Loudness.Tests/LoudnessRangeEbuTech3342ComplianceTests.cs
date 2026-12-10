using System;
using Xunit;
using Xunit.Abstractions;

namespace NAudio.Loudness.Tests;

/// <summary>
/// EBU Tech 3342 Loudness Range (LRA) Compliance Tests.
/// These tests validate that the LRA implementation complies with EBU Tech 3342 specification
/// by using the test signals defined in EbuTech3342TestSignals.
/// </summary>
public class LoudnessRangeEbuTech3342ComplianceTests
{
    private readonly ITestOutputHelper _output;

    public LoudnessRangeEbuTech3342ComplianceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void L1_ConstantLoudness_ShouldHaveZeroLRA()
    {
        // Arrange
        int sampleRate = 44100;
        var signal = EbuTech3342TestSignals.ConstantLoudness_23LUFS(sampleRate, 5.0);
        var meter = new LoudnessMeter(sampleRate, 1);

        // Act
        meter.AddSamples(signal);
        double lra = meter.LoudnessRange;

        // Assert - constant signal should have zero loudness range
        Assert.Equal(0.0, lra, 1);
        _output.WriteLine($"L1 Constant Loudness Test: LRA = {lra:F2} LU (expected: 0.0 LU)");
    }

    // Integration tests with LoudnessMeter are complex due to sliding window behavior.
    // The core LRA algorithm validation is done through LoudnessRangeCalculatorTests.
    // These tests verify that LoudnessMeter correctly integrates with the LRA calculation.

    [Fact]
    public void LoudnessMeter_LRA_ConstantSignal_ReturnsZero()
    {
        // Arrange
        int sampleRate = 44100;
        var signal = EbuTech3342TestSignals.ConstantLoudness_23LUFS(sampleRate, 5.0);
        var meter = new LoudnessMeter(sampleRate, 1);

        // Act
        meter.AddSamples(signal);
        double lra = meter.LoudnessRange;

        // Assert
        Assert.Equal(0.0, lra, 1);
    }

    [Fact]
    public void LoudnessMeter_LRA_SoftPassageFifteenLuBelowLoud_IsNotGatedOut()
    {
        // Arrange: 20 s at about -20 LUFS followed by 20 s at about -35 LUFS (1 kHz sine, mono).
        // The 15 LU step is inside the EBU Tech 3342 relative gate (-20 LU below the energy mean),
        // so the quiet passage must still count towards the range.
        int sampleRate = 48000;
        double loudAmplitude = Math.Pow(10.0, (-20.0 + 3.01) / 20.0);
        double quietAmplitude = Math.Pow(10.0, (-35.0 + 3.01) / 20.0);
        var meter = new LoudnessMeter(sampleRate, 1);

        // Act
        meter.AddSamples(SignalGenerator.Sine(1000, loudAmplitude, sampleRate, 20, 1));
        meter.AddSamples(SignalGenerator.Sine(1000, quietAmplitude, sampleRate, 20, 1));
        double lra = meter.LoudnessRange;

        // Assert
        _output.WriteLine($"Soft passage LRA = {lra:F2} LU (expected: about 15 LU)");
        Assert.InRange(lra, 14.0, 16.0);
    }

    [Fact]
    public void LoudnessMeter_LRA_UnequalPassages_SoftPassageBelowArithmeticMinusTenIsKept()
    {
        // Arrange: 40 s at about -20 LUFS followed by 20 s at about -38 LUFS.
        // The arithmetic mean of the short-term values is about -26 LUFS, so a -10 LU gate
        // on that mean would drop the -38 LUFS passage. The energy-domain mean is about -21.7 LUFS,
        // and the -20 LU relative gate (about -41.7 LUFS) keeps it: expected LRA about 18 LU.
        int sampleRate = 48000;
        double loudAmplitude = Math.Pow(10.0, (-20.0 + 3.01) / 20.0);
        double quietAmplitude = Math.Pow(10.0, (-38.0 + 3.01) / 20.0);
        var meter = new LoudnessMeter(sampleRate, 1);

        // Act
        meter.AddSamples(SignalGenerator.Sine(1000, loudAmplitude, sampleRate, 40, 1));
        meter.AddSamples(SignalGenerator.Sine(1000, quietAmplitude, sampleRate, 20, 1));
        double lra = meter.LoudnessRange;

        // Assert
        _output.WriteLine($"Unequal passages LRA = {lra:F2} LU (expected: about 18 LU)");
        Assert.InRange(lra, 17.0, 19.0);
    }
}
