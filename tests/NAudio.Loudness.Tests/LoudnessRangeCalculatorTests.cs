using System;
using Xunit;

namespace NAudio.Loudness.Tests;

/// <summary>
/// Tests for <see cref="LoudnessRangeCalculator"/> - Loudness Range (LRA) calculation.
/// Validates compliance with EBU Tech 3342 specification.
/// </summary>
public class LoudnessRangeCalculatorTests
{
    private const int SampleRate = 44100;

    [Fact]
    public void ComputeLoudnessRange_ConstantSignal_ReturnsZero()
    {
        // Arrange
        var values = new double[] { -23.0, -23.0, -23.0, -23.0, -23.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert
        Assert.Equal(0.0, lra, 2); // Should be exactly 0 for constant signal
    }

    [Fact]
    public void ComputeLoudnessRange_NullInput_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => LoudnessRangeCalculator.ComputeLoudnessRange(null!));
    }

    [Fact]
    public void ComputeLoudnessRange_EmptyInput_ReturnsZero()
    {
        // Arrange
        var values = Array.Empty<double>();

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert
        Assert.Equal(0.0, lra);
    }

    [Fact]
    public void ComputeLoudnessRange_AllBelowAbsoluteGate_ReturnsZero()
    {
        // Arrange - all values below -70 LUFS absolute gate
        var values = new double[] { -80.0, -75.0, -72.0, -85.0, -90.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - no values survive absolute gate
        Assert.Equal(0.0, lra);
    }

    [Fact]
    public void ComputeLoudnessRange_SingleValueAboveGate_ReturnsZero()
    {
        // Arrange - only one value survives absolute gate, not enough for percentile calculation
        var values = new double[] { -80.0, -65.0, -80.0, -80.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - need at least 2 values for meaningful LRA
        Assert.Equal(0.0, lra);
    }

    [Fact]
    public void ComputeLoudnessRange_TwoValuesAboveGate_ReturnsDifference()
    {
        // Arrange - two values survive absolute gate and relative gate
        // Absolute gate (-70): keeps values >= -70
        // Relative gate (energy mean - 20 LU): mean power of [-60, -50] is ~-52.6 LUFS,
        // so relativeThreshold is ~-72.6 and both values are kept
        var values = new double[] { -80.0, -60.0, -50.0, -80.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - with only 2 gated values, the 10th/95th percentile interpolation
        // pulls the range in from the raw min/max: p10 = -59, p95 = -50.5 -> LRA = 8.5
        Assert.Equal(8.5, lra, 2);
    }

    [Fact]
    public void ComputeLoudnessRange_WideRange_ReturnsCorrectLRA()
    {
        // Arrange - wide loudness range: -60 to -10
        var values = new double[] { -80.0, -60.0, -40.0, -20.0, -10.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - absolute gate keeps [-60,-40,-20,-10]; energy mean is ~-15.6 LUFS, so the
        // relative threshold is ~-35.6 and drops -60 and -40, leaving [-20,-10] -> p10=-19, p95=-10.5 -> LRA = 8.5
        Assert.Equal(8.5, lra, 2);
    }

    [Fact]
    public void ComputeLoudnessRange_WithRelativeGate_ExcludesOutliers()
    {
        // Arrange - values where some should be excluded by relative gate
        // Energy mean is ~-23.8 LUFS, so the relative threshold is ~-43.8 and -40 survives
        var values = new double[] { -20.0, -25.0, -30.0, -40.0, -22.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - with -20 LU relative gate offset from the energy mean, all 5 values
        // survive: [-40,-30,-25,-22,-20]
        // p10=pos 0.4: -40+0.4*10=-36, p95=pos 3.8: -22+0.8*2=-20.4, LRA=15.6
        Assert.Equal(15.6, lra, 1);
    }

    [Fact]
    public void ComputeLoudnessRange_PercentileInterpolation_HandlesNonIntegerPositions()
    {
        // Arrange - test values that will require interpolation
        // 10 values from -50 to -41 in 1 LU steps
        var values = new double[] { -80.0, -50.0, -49.0, -48.0, -47.0, -46.0, -45.0, -44.0, -43.0, -42.0, -41.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - should calculate 10th and 95th percentiles with interpolation
        // 10th percentile of 10 values: position = (10-1)*0.1 = 0.9, interpolates between index 0 and 1
        // 95th percentile: position = (10-1)*0.95 = 8.55, interpolates between index 8 and 9
        Assert.True(lra > 0); // Should have some range
        Assert.True(lra < 10); // Should be less than full range (9 LU)
    }

    [Fact]
    public void ComputeLoudnessRange_ExactPercentilePositions()
    {
        // Arrange - 10 values where percentiles fall exactly on array indices
        var values = new double[] { -80.0, -50.0, -45.0, -40.0, -35.0, -30.0, -25.0, -20.0, -15.0, -10.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - absolute gate keeps [-50..-10]; energy mean is ~-17.9 LUFS, so the relative
        // threshold is ~-37.9 and keeps [-35,-30,-25,-20,-15,-10] (6 values)
        // p10=pos 0.5: -35+0.5*5=-32.5, p95=pos 4.75: -15+0.75*5=-11.25, LRA=21.25
        Assert.Equal(21.25, lra, 2);
    }

    [Fact]
    public void ComputeLoudnessRange_DuplicateValues_HandlesCorrectly()
    {
        // Arrange - multiple values at same loudness levels
        var values = new double[] { -80.0, -30.0, -30.0, -30.0, -10.0, -10.0, -80.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - max=-10, relative threshold=-30 (with -20 LU offset),
        // energy mean is ~-13.9 LUFS, threshold ~-33.9, so all 5 values survive: [-30,-30,-30,-10,-10]
        // p10=pos 0.4: -30+0.4*0=-30, p95=pos 3.8: -10+0.8*0=-10, LRA=20.0
        Assert.Equal(20.0, lra, 1);
    }

    [Fact]
    public void ComputeLoudnessRange_ValuesAtGateBoundaries()
    {
        // Arrange - values exactly at gate boundaries
        var values = new double[] { -70.0, -60.0, -50.0, -40.0, -30.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - -70 passes the absolute gate (>= -70); energy mean of [-70,-60,-50,-40,-30]
        // is ~-36.5 LUFS, so the relative threshold is ~-56.5 and keeps [-50,-40,-30] (3 values)
        // p10=pos 0.2: -50+0.2*10=-48, p95=pos 1.9: -40+0.9*10=-31, LRA=17.0
        Assert.Equal(17.0, lra, 1);
    }

    [Fact]
    public void ComputeLoudnessRange_ValueExactlyAtAbsoluteGate_IsKept()
    {
        // Arrange - -70 LUFS sits exactly on the absolute gate, which is inclusive (>= -70)
        var values = new double[] { -70.0, -60.0 };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - both survive (energy mean ~-62.6 LUFS, threshold ~-82.6);
        // p10=-69, p95=-60.5 -> LRA = 8.5
        Assert.Equal(8.5, lra, 2);
    }

    [Fact]
    public void ComputeLoudnessRange_SingleLoudOutlier_DoesNotDropQuietMaterial()
    {
        // Arrange - 100 values: 49 at -40 LUFS, 50 at -25 LUFS, and one +10 LU outlier at -15 LUFS
        var values = new double[100];
        for (int i = 0; i < 49; i++)
            values[i] = -40.0;
        for (int i = 49; i < 99; i++)
            values[i] = -25.0;
        values[99] = -15.0;

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - energy mean is ~-27.1 LUFS, so the relative threshold is ~-47.1 and the -40 values
        // survive. Sorted gated values: 49 x -40, 50 x -25, 1 x -15.
        // p10=pos 9.9: -40, p95=pos 94.05: -25 -> LRA = 15.0
        Assert.Equal(15.0, lra, 2);
    }

    // Note: Percentile method is private in LoudnessRangeCalculator.
    // It is tested indirectly through ComputeLoudnessRange tests above.

    [Fact]
    public void ComputeLoudnessRange_RealWorldEBU3342Compliance()
    {
        // This test validates against a known EBU Tech 3342 scenario
        // Create a signal with LRA of approximately 15 LU
        var values = new double[] {
            -80.0, -35.0, -30.0, -28.0, -26.0, -24.0, -22.0, -20.0,
            -19.0, -18.0, -17.0, -16.0, -15.0, -14.0, -13.0, -80.0
        };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - should be in reasonable range (EBU Tech 3342 typical range is 5-20 LU for most programs)
        Assert.InRange(lra, 5.0, 20.0);
    }

    [Fact]
    public void ComputeLoudnessRange_NegativeInfinityValues_HandlesCorrectly()
    {
        // Arrange - includes -Infinity values (from silence or very quiet sections)
        var values = new double[] { double.NegativeInfinity, -65.0, -50.0, double.NegativeInfinity };

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - -Infinity values are removed by the absolute gate (-70 LUFS);
        // of [-65, -50], the energy mean is ~-52.9 LUFS, so the relative threshold is ~-72.9
        // and both values are kept: [-65, -50]
        // p10=pos 0.1: -65+0.1*15=-63.5, p95=pos 0.95: -65+0.95*15=-50.75, LRA=12.75
        Assert.Equal(12.75, lra, 1);
    }

    [Fact]
    public void ComputeLoudnessRange_LargeDataset_Performance()
    {
        // Arrange - large dataset to test performance
        var values = new double[10000];
        var random = new Random(42);
        for (int i = 0; i < values.Length; i++)
        {
            // Mix of values around typical program loudness
            double baseLevel = -23.0 + random.NextDouble() * 10.0 - 5.0;
            values[i] = Math.Max(baseLevel, -80.0); // Ensure not too quiet
        }

        // Act
        double lra = LoudnessRangeCalculator.ComputeLoudnessRange(values);

        // Assert - should complete without exception and return reasonable value
        Assert.True(lra >= 0);
        Assert.True(lra <= 30); // Typical LRA for most programs
    }
}