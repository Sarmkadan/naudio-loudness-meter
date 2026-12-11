using System.Globalization;
using System.IO;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Loudness;
using Xunit;

namespace LoudnessCli.Tests;

/// <summary>
/// In-process tests for the <c>loudness</c> CLI. Each test writes its WAV inputs into a private
/// temporary directory that is removed in <see cref="Dispose"/>.
/// </summary>
public class ProgramTests : IDisposable
{
    private const int SampleRate = 48000;
    private const int Channels = 2;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "loudness-cli-tests-" + Guid.NewGuid().ToString("N"));

    public ProgramTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void NoArguments_PrintsUsage_ReturnsZero()
    {
        var (code, stdout, _) = Invoke();

        Assert.Equal(0, code);
        Assert.Contains("loudness scan", stdout);
        Assert.Contains("loudness normalize", stdout);
        Assert.Contains("loudness compare", stdout);
    }

    [Fact]
    public void UnknownCommand_ReturnsOne_AndNamesTheCommand()
    {
        var (code, _, stderr) = Invoke("bogus");

        Assert.Equal(1, code);
        Assert.Contains("Unknown command 'bogus'.", stderr);
    }

    [Fact]
    public void Scan_MissingPath_ReturnsOne_WithNoFilesFound()
    {
        string missing = Path.Combine(_dir, "does-not-exist.wav");

        var (code, _, stderr) = Invoke("scan", missing);

        Assert.Equal(1, code);
        Assert.Contains("No files found.", stderr);
    }

    [Fact]
    public void Scan_JsonOutput_IsValidJson_AndSilentFileReportsNegativeInfinity()
    {
        WriteSilence("silent.wav", seconds: 10);

        // Scanning the directory keys the entry by its relative path, i.e. "silent.wav".
        var (code, stdout, _) = Invoke("scan", _dir, "--json", "--quiet");

        Assert.Equal(0, code);
        using var doc = JsonDocument.Parse(stdout);
        var entry = doc.RootElement.GetProperty("silent.wav");
        Assert.Equal("-inf", entry.GetProperty("integratedLufs").GetString());
    }

    [Fact]
    public void Normalize_ToMinus23Lufs_OutputMeasuresWithinHalfLu()
    {
        // 1 kHz sine at -30 dBFS measures about -30 LUFS, so the normalizer must apply roughly +7 LU.
        // The ceiling is raised to +10 dBTP so it does not limit the gain: with the default -1 dBTP
        // the applied gain is capped near -0.6 dB for this input and the output stays near -30 LUFS.
        string input = WriteSine("quiet.wav", amplitude: 0.0316, seconds: 10);
        string output = Path.Combine(_dir, "normalized.wav");

        var (code, _, _) = Invoke("normalize", input, output, "-23", "+10");

        Assert.Equal(0, code);
        Assert.True(File.Exists(output));
        using var reader = new AudioFileReader(output);
        double measured = reader.MeasureLoudness().IntegratedLufs;
        Assert.InRange(measured, -23.5, -22.5);
    }

    [Fact]
    public void Normalize_InvalidTarget_ReturnsOne_AndWritesNoOutput()
    {
        string input = WriteSine("in.wav", amplitude: 0.1, seconds: 1);
        string output = Path.Combine(_dir, "out.wav");

        var (code, _, stderr) = Invoke("normalize", input, output, "loud");

        Assert.Equal(1, code);
        Assert.Contains("Invalid target: 'loud'", stderr);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Compare_TwoFiles_PrintsMetricRowsWithDelta()
    {
        // Amplitude 0.1 vs 0.05 is a 6.02 dB difference, so the integrated delta should be close to 6 LU.
        string loud = WriteSine("loud.wav", amplitude: 0.1, seconds: 10);
        string quiet = WriteSine("quiet.wav", amplitude: 0.05, seconds: 10);

        var (code, stdout, _) = Invoke("compare", loud, quiet);

        Assert.Equal(0, code);
        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Metric\tFileA\tFileB\tDelta", lines[0]);
        Assert.StartsWith("Integrated LUFS\t", lines[1]);
        Assert.StartsWith("True Peak dBTP\t", lines[2]);
        Assert.StartsWith("Momentary Max LUFS\t", lines[3]);

        string delta = lines[1].Split('\t')[3].Trim();
        Assert.InRange(double.Parse(delta, CultureInfo.InvariantCulture), 5.5, 6.5);
    }

    private (int Code, string Stdout, string Stderr) Invoke(params string[] args)
    {
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        int code = Program.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private string WriteSine(string name, double amplitude, double seconds)
    {
        int frames = (int)(SampleRate * seconds);
        var samples = new float[frames * Channels];
        double w = 2.0 * Math.PI * 1000.0 / SampleRate;
        for (int n = 0; n < frames; n++)
        {
            float v = (float)(amplitude * Math.Sin(w * n));
            for (int c = 0; c < Channels; c++)
                samples[n * Channels + c] = v;
        }
        return WriteWav(name, samples);
    }

    private string WriteSilence(string name, double seconds)
        => WriteWav(name, new float[(int)(SampleRate * seconds) * Channels]);

    private string WriteWav(string name, float[] samples)
    {
        string path = Path.Combine(_dir, name);
        using var writer = new WaveFileWriter(path, new WaveFormat(SampleRate, 16, Channels));
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }
}
