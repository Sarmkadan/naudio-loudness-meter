using System;
using System.Collections.Generic;

namespace NAudio.Loudness.Tests;

/// <summary>
/// Synthetic test-signal generators modelled on the EBU Tech 3341 minimum test signals for
/// EBU R128 loudness-meter verification.
/// </summary>
/// <remarks>
/// Reference: EBU Tech 3341 "Loudness Metering: 'EBU Mode' metering to supplement EBU R 128".
/// Only Test cases 1 and 2 of Tech 3341 are reproduced here one-to-one in spirit (1 kHz sine at
/// -23 LUFS and -33 LUFS). The remaining generators are project-specific signals used by
/// <c>LoudnessMeterEbuR128ComplianceTests</c>; they are not numbered EBU test cases.
/// Expected readings in the per-method documentation are the tolerance bands asserted by
/// <c>LoudnessMeterEbuR128ComplianceTests</c>, not the tolerances printed in Tech 3341.
/// All generators return interleaved <see cref="float"/> samples in the range [-1, 1].
/// </remarks>
internal static class EbuTech3341TestSignals
{
    /// <summary>
    /// Computes the peak amplitude of a 1 kHz sine wave that will measure the
    /// given integrated LUFS on a mono channel. For a mono sine the mean-square
    /// is A^2/2 (crest factor 3.01 dB), while for stereo (two identical channels)
    /// the two half-powers sum to A^2 and the crest factor cancels. So mono
    /// needs sqrt(2) more amplitude than stereo for the same LUFS reading.
    /// </summary>
    /// <param name="targetLufs">Desired integrated loudness in LUFS (for example <c>-23.0</c>).</param>
    /// <returns>Linear peak amplitude for a single-channel sine at the given loudness.</returns>
    private static double MonoAmplitudeForLufs(double targetLufs)
    {
        return Math.Pow(10.0, targetLufs / 20.0) * Math.Sqrt(2.0);
    }

    /// <summary>
    /// Mono 1 kHz sine at -23 LUFS. Corresponds to the level of EBU Tech 3341 Test case 1
    /// (1 kHz sine at -23 LUFS, 20 s), which is defined there in stereo; this generator is
    /// mono and defaults to 30 s.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples, <c>sampleRate * durationSeconds</c> frames long. Expected
    /// reading: integrated, momentary and short-term loudness in the band -23.6 to -22.4 LUFS
    /// (asserted by the compliance tests; Tech 3341 Case 1 itself specifies -23.0 ±0.1 LU).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative,
    /// because the sample buffer cannot be allocated.
    /// </exception>
    public static float[] ToneBurst1kHz_23LUFS(int sampleRate, double durationSeconds = 30.0)
    {
        double amplitude = MonoAmplitudeForLufs(-23.0);
        return SignalGenerator.Sine(1000, amplitude, sampleRate, durationSeconds, 1);
    }

    /// <summary>
    /// Mono 1 kHz sine at -33 LUFS. Corresponds to EBU Tech 3341 Test case 2 (1 kHz sine at
    /// -33 LUFS), here generated in mono with a default length of 30 s.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples, <c>sampleRate * durationSeconds</c> frames long. Expected
    /// integrated loudness in the band -33.6 to -32.4 LUFS (asserted by the compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative.
    /// </exception>
    public static float[] ToneBurst1kHz_33LUFS(int sampleRate, double durationSeconds = 30.0)
    {
        double amplitude = MonoAmplitudeForLufs(-33.0);
        return SignalGenerator.Sine(1000, amplitude, sampleRate, durationSeconds, 1);
    }

    /// <summary>
    /// Mono 1 kHz sine at -10 LUFS (loud reference level). This is a project-specific level and
    /// does not correspond to a numbered EBU Tech 3341 test case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples, <c>sampleRate * durationSeconds</c> frames long. Expected
    /// integrated loudness in the band -10.6 to -9.4 LUFS (asserted by the compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative.
    /// </exception>
    public static float[] ToneBurst1kHz_10LUFS(int sampleRate, double durationSeconds = 30.0)
    {
        double amplitude = MonoAmplitudeForLufs(-10.0);
        return SignalGenerator.Sine(1000, amplitude, sampleRate, durationSeconds, 1);
    }

    /// <summary>
    /// Mono gating test: repeating 1 s blocks of 1 kHz sine at -23 LUFS followed by 1 s of
    /// silence. Project-specific pattern; not a numbered EBU Tech 3341 case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Total length in seconds, split into 1 s slots. Defaults to <c>60.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples totalling <c>sampleRate * durationSeconds</c> frames (the final
    /// slot is truncated to the remaining time). Returns an empty array when
    /// <paramref name="durationSeconds"/> is zero or negative. Expected integrated loudness in
    /// the band -24.5 to -22.0 LUFS over a 30 s run, because silent blocks are removed by the
    /// absolute gate (asserted by the compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × a slot length is negative.
    /// </exception>
    public static float[] AlternatingToneBursts(int sampleRate, double durationSeconds = 60.0)
    {
        double loudAmplitude = MonoAmplitudeForLufs(-23.0);
        var buffer = new List<float>();
        double remaining = durationSeconds;

        while (remaining > 0)
        {
            buffer.AddRange(SignalGenerator.Sine(1000, loudAmplitude, sampleRate, Math.Min(1.0, remaining), 1));
            remaining -= 1.0;

            if (remaining <= 0) break;

            buffer.AddRange(SignalGenerator.Silence(sampleRate, Math.Min(1.0, remaining), 1));
            remaining -= 1.0;
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Mono gating test: repeating 0.5 s blocks of 1 kHz sine at -23 LUFS followed by 9.5 s of
    /// silence. Project-specific pattern; not a numbered EBU Tech 3341 case. Only the tone
    /// blocks are expected to contribute to integrated loudness, because silent blocks fall
    /// below the -70 LUFS absolute gate.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Total length in seconds. Defaults to <c>60.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples totalling <c>sampleRate * durationSeconds</c> frames. Returns an
    /// empty array when <paramref name="durationSeconds"/> is zero or negative. Expected
    /// integrated loudness in the band -25.0 to -21.0 LUFS over a 30 s run (asserted by the
    /// compliance tests; boundary blocks at tone/silence transitions widen the band).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × a segment length is negative.
    /// </exception>
    public static float[] ToneBurstWithPauses(int sampleRate, double durationSeconds = 60.0)
    {
        double loudAmplitude = MonoAmplitudeForLufs(-23.0);

        var buffer = new List<float>();
        double remaining = durationSeconds;

        while (remaining > 0)
        {
            buffer.AddRange(SignalGenerator.Sine(1000, loudAmplitude, sampleRate, Math.Min(0.5, remaining), 1));
            remaining -= 0.5;

            if (remaining <= 0) break;

            buffer.AddRange(SignalGenerator.Silence(sampleRate, Math.Min(9.5, remaining), 1));
            remaining -= 9.5;
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Mono 1 kHz reference tone at -23 LUFS, used to exercise the K-weighting response at 1 kHz.
    /// Despite the name, this generator produces a single frequency only; the 100 Hz and 10 kHz
    /// components described in the compliance tests are not generated here. Project-specific;
    /// not a numbered EBU Tech 3341 case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples, <c>sampleRate * durationSeconds</c> frames long. Expected
    /// integrated loudness in the band -23.1 to -22.9 LUFS (asserted by the compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative.
    /// </exception>
    public static float[] MultiFrequencyTest(int sampleRate, double durationSeconds = 30.0)
    {
        double amplitude = MonoAmplitudeForLufs(-23.0);
        return SignalGenerator.Sine(1000, amplitude, sampleRate, durationSeconds, 1);
    }

    /// <summary>
    /// Stereo 1 kHz sine with identical content on both channels, nominally at -23 LUFS. This is
    /// the stereo counterpart of EBU Tech 3341 Test case 1. Note that the amplitude uses the
    /// linear value <c>10^(-23/20)</c> per channel, without the mono √2 correction applied by
    /// the other generators.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Two-channel interleaved samples (L, R, L, R, …), <c>sampleRate * durationSeconds * 2</c>
    /// values long. Expected integrated loudness in the band -23.1 to -22.9 LUFS (asserted by the
    /// compliance tests; Tech 3341 Case 1 specifies -23.0 ±0.1 LU).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative.
    /// </exception>
    public static float[] StereoTestSignal(int sampleRate, double durationSeconds = 30.0)
    {
        double amplitude = Math.Pow(10.0, -23.0 / 20.0);
        return SignalGenerator.Sine(1000, amplitude, sampleRate, durationSeconds, 2);
    }

    /// <summary>
    /// Mono digital silence. Used to confirm that a meter reports no loudness when every block
    /// fails the -70 LUFS absolute gate. Project-specific; not a numbered EBU Tech 3341 case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Signal length in seconds. Defaults to <c>30.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples, all zero, <c>sampleRate * durationSeconds</c> frames long.
    /// Expected integrated loudness: <c>double.NegativeInfinity</c> (asserted exactly by the
    /// compliance tests), with no blocks passing the absolute gate.
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × <paramref name="durationSeconds"/> is negative.
    /// </exception>
    public static float[] SilenceTest(int sampleRate, double durationSeconds = 30.0)
    {
        return SignalGenerator.Silence(sampleRate, durationSeconds, 1);
    }

    /// <summary>
    /// Mono absolute-gate test: alternating 5 s segments of 1 kHz sine at -75 LUFS (below the
    /// -70 LUFS absolute gate) and -65 LUFS (above it), starting with -75 LUFS. Project-specific;
    /// not a numbered EBU Tech 3341 case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Total length in seconds, split into 5 s segments. Defaults to <c>20.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples totalling <c>sampleRate * durationSeconds</c> frames (the final
    /// segment is truncated). Expected integrated loudness in the band -68.0 to -62.0 LUFS over
    /// a 20 s run, because only the -65 LUFS segments pass the absolute gate (asserted by the
    /// compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × a segment length is negative.
    /// </exception>
    public static float[] AbsoluteGateThresholdTest(int sampleRate, double durationSeconds = 20.0)
    {
        var buffer = new List<float>();
        double amplitudeBelow = MonoAmplitudeForLufs(-75.0);
        double amplitudeAbove = MonoAmplitudeForLufs(-65.0);
        double remaining = durationSeconds;

        buffer.AddRange(SignalGenerator.Sine(1000, amplitudeBelow, sampleRate, Math.Min(5.0, remaining), 1));
        remaining -= 5.0;

        if (remaining <= 0) return buffer.ToArray();

        buffer.AddRange(SignalGenerator.Sine(1000, amplitudeAbove, sampleRate, Math.Min(5.0, remaining), 1));
        remaining -= 5.0;

        if (remaining <= 0) return buffer.ToArray();

        buffer.AddRange(SignalGenerator.Sine(1000, amplitudeBelow, sampleRate, Math.Min(5.0, remaining), 1));
        remaining -= 5.0;

        if (remaining <= 0) return buffer.ToArray();

        buffer.AddRange(SignalGenerator.Sine(1000, amplitudeAbove, sampleRate, remaining, 1));

        return buffer.ToArray();
    }

    /// <summary>
    /// Mono relative-gate test: 10 s of 1 kHz sine at -20 LUFS followed by the remainder of the
    /// signal at -40 LUFS. The quieter section is expected to fall below the relative gate
    /// (-10 LU under the mean of absolute-gated blocks). Project-specific; not a numbered EBU
    /// Tech 3341 case.
    /// </summary>
    /// <param name="sampleRate">Sample rate in Hz (for example <c>48000</c>).</param>
    /// <param name="durationSeconds">Total length in seconds. Defaults to <c>20.0</c>.</param>
    /// <returns>
    /// Mono interleaved samples totalling <c>sampleRate * durationSeconds</c> frames. Expected
    /// integrated loudness in the band -22.0 to -18.0 LUFS over a 20 s run, dominated by the
    /// -20 LUFS section (asserted by the compliance tests).
    /// </returns>
    /// <exception cref="OverflowException">
    /// Thrown when <paramref name="sampleRate"/> × a segment length is negative.
    /// </exception>
    public static float[] RelativeGateThresholdTest(int sampleRate, double durationSeconds = 20.0)
    {
        var buffer = new List<float>();
        double loudAmplitude = MonoAmplitudeForLufs(-20.0);
        double quietAmplitude = MonoAmplitudeForLufs(-40.0);
        double remaining = durationSeconds;

        buffer.AddRange(SignalGenerator.Sine(1000, loudAmplitude, sampleRate, Math.Min(10.0, remaining), 1));
        remaining -= 10.0;

        if (remaining <= 0) return buffer.ToArray();

        buffer.AddRange(SignalGenerator.Sine(1000, quietAmplitude, sampleRate, remaining, 1));

        return buffer.ToArray();
    }
}
