using NAudio.Loudness;
using NAudio.Wave;
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
{
    PrintUsage();
    return 0;
}

switch (args[0])
{
    case "scan":
        return Scan(args.Skip(1).ToArray());
    case "normalize":
        return Normalize(args.Skip(1).ToArray());
    case "compare":
        return Compare(args.Skip(1).ToArray());
    default:
        Console.Error.WriteLine($"Unknown command '{args[0]}'.");
        PrintUsage();
        return 1;
}

static int Scan(string[] a)
{
    var commandTimer = Stopwatch.StartNew();
    bool verbose = a.Contains("--verbose");
    var inputs = a.Where(arg => arg != "--json" && arg != "--quiet" && arg != "--verbose").ToArray();

    if (inputs.Length < 1)
    {
        Console.Error.WriteLine("usage: loudness scan <input.wav> [input2.wav ...] or <directory> [--json] [--quiet] [--verbose]");
        return 1;
    }

    bool jsonOutput = a.Contains("--json");
    bool quiet = a.Contains("--quiet");

    // Key is the path relative to the directory argument it was found under
    // (or the argument itself for explicit files), so duplicate base names stay distinct.
    var files = new List<(string Key, string FilePath)>();
    int failed = 0;
    foreach (var arg in inputs)
    {
        if (Directory.Exists(arg))
        {
            foreach (var found in Directory.EnumerateFiles(arg, "*.wav", SearchOption.AllDirectories))
            {
                files.Add((Path.GetRelativePath(arg, found), found));
            }
        }
        else if (File.Exists(arg))
        {
            files.Add((arg, arg));
        }
        else
        {
            failed++;
            Console.Error.WriteLine($"File not found: {arg}");
            Log(verbose, "scan", $"file={LogValue(arg)} status=skipped reason=not-found");
        }
    }

    if (files.Count == 0)
    {
        Console.Error.WriteLine("No files found.");
        Log(verbose, "scan", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        return 1;
    }

    var results = new List<(string Key, string FilePath, LoudnessAnalysis Analysis)>();
    foreach (var (key, file) in files)
    {
        var fileTimer = Stopwatch.StartNew();
        Log(verbose, "scan", $"file={LogValue(file)} status=start");
        try
        {
            using var reader = new AudioFileReader(file);
            var duration = reader.TotalTime;
            var showProgress = !quiet && duration.TotalSeconds > 10;

            if (showProgress)
            {
                Console.Error.Write($"Processing {Path.GetFileName(file)} ({duration:mm\\:ss}/{duration:mm\\:ss})... 0%");
            }

            // Measure loudness with progress tracking
            var result = MeasureLoudnessWithProgress(reader, showProgress, Path.GetFileName(file), duration, quiet);
            results.Add((key, file, result));

            if (showProgress)
            {
                Console.Error.Write($"\rProcessing {Path.GetFileName(file)} ({duration:mm\\:ss}/{duration:mm\\:ss})... 100%\n");
            }

            Log(verbose, "scan", $"file={LogValue(file)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            failed++;
            Console.Error.WriteLine($"Error processing {file}: {ex.Message}");
        }
    }

    if (jsonOutput)
    {
        // Build a single JSON object where each property is the relative file path
        // and its value is an object containing the full analysis.
        // Failed files are omitted; the exit code reports them.
        var jsonObject = new Dictionary<string, object>();
        foreach (var (key, _, r) in results)
        {
            jsonObject[key] = new
            {
                integratedLufs = r.IntegratedLufs,
                momentaryMax = r.MomentaryMax,
                shortTermMax = r.ShortTermMax,
                truePeakDb = r.TruePeakDb
            };
        }

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonLoudnessConverter() }
        };
        Console.WriteLine(JsonSerializer.Serialize(jsonObject, options));
    }
    else
    {
        Console.WriteLine("File\tIntegrated LUFS\tLoudness Range LU\tTrue Peak dBTP");
        foreach (var (_, filePath, result) in results)
        {
            Console.WriteLine($"{Path.GetFileName(filePath)}\t{Fmt(result.IntegratedLufs)}\t{Num(result.LoudnessRange)}\t{Fmt(result.TruePeakDb)}");
        }
        if (results.Count > 0)
        {
            // Silent files report -inf LUFS/dBTP; leave them out of the averages so one
            // silent file does not turn the whole summary into -inf.
            var analyses = results.Select(r => r.Analysis).ToList();
            Console.WriteLine($"Summary\t{Fmt(FiniteMean(analyses.Select(a => a.IntegratedLufs)))}\t{Num(analyses.Average(a => a.LoudnessRange))}\t{Fmt(FiniteMean(analyses.Select(a => a.TruePeakDb)))}");
        }
    }
    Log(verbose, "scan", $"fileCount={files.Count} totalElapsedMs={commandTimer.ElapsedMilliseconds}");
    return failed > 0 ? 1 : 0;
}

static int Normalize(string[] a)
{
    var commandTimer = Stopwatch.StartNew();
    bool verbose = a.Contains("--verbose");
    var positional = a.Where(arg => arg != "--verbose").ToArray();

    if (positional.Length < 2)
    {
        Console.Error.WriteLine("usage: loudness normalize <input.wav> <output.wav> [targetLufs=-23|spotify|ebu|youtube|podcast] [ceilingDbtp=-1] [--verbose]");
        return 1;
    }

    string input = positional[0], output = positional[1];

    if (!File.Exists(input))
    {
        Log(verbose, "normalize", $"file={LogValue(input)} status=skipped reason=not-found");
        Log(verbose, "normalize", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        Console.Error.WriteLine($"File not found: {input}");
        return 1;
    }

    double target = -23.0;
    if (positional.Length > 2 && !CliArguments.TryParseTarget(positional[2], out target))
    {
        Console.Error.WriteLine($"Invalid target: '{positional[2]}'. Must be a finite number or one of: spotify, ebu, youtube, podcast.");
        return 1;
    }

    double ceiling = -1.0;
    if (positional.Length > 3 && !CliArguments.TryParseFinite(positional[3], out ceiling))
    {
        Console.Error.WriteLine($"Invalid ceiling: '{positional[3]}'. Must be a finite number in dBTP, e.g. -1.");
        return 1;
    }

    var fileTimer = Stopwatch.StartNew();
    Log(verbose, "normalize", $"file={LogValue(input)} status=start");
    double gain;
    using (var probe = new AudioFileReader(input))
    {
        var measured = probe.ToSampleProvider().MeasureLoudness();
        gain = measured.GainToReach(target);
        Console.WriteLine($"Measured {Fmt(measured.IntegratedLufs)} LUFS -> applying {SignedLu(gain)} LU");
    }

    using (var reader = new AudioFileReader(input))
    {
        var normalized = new LoudnessNormalizingSampleProvider(
            reader.ToSampleProvider(), gain, ceiling);
        WaveFileWriter.CreateWaveFile16(output, normalized);
    }

    Console.WriteLine($"Wrote {output}");
    Log(verbose, "normalize", $"file={LogValue(input)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
    Log(verbose, "normalize", $"fileCount=1 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
    return 0;
}

static int Compare(string[] a)
{
    var commandTimer = Stopwatch.StartNew();
    bool verbose = a.Contains("--verbose");
    var positional = a.Where(arg => arg != "--verbose").ToArray();

    // Expected: compare <fileA.wav> <fileB.wav> [mode]
    if (positional.Length < 2)
    {
        Console.Error.WriteLine("usage: loudness compare <fileA.wav> <fileB.wav> [mode] [--verbose]");
        return 1;
    }

    string fileA = positional[0];
    string fileB = positional[1];
    // mode argument is currently unused; kept for future extension
    // string mode = a.Length > 2 ? a[2] : "all";

    if (!File.Exists(fileA))
    {
        Log(verbose, "compare", $"file={LogValue(fileA)} status=skipped reason=not-found");
        Log(verbose, "compare", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        Console.Error.WriteLine($"File not found: {fileA}");
        return 1;
    }

    if (!File.Exists(fileB))
    {
        Log(verbose, "compare", $"file={LogValue(fileB)} status=skipped reason=not-found");
        Log(verbose, "compare", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        Console.Error.WriteLine($"File not found: {fileB}");
        return 1;
    }

    LoudnessAnalysis analysisA;
    LoudnessAnalysis analysisB;

    var fileTimer = Stopwatch.StartNew();
    Log(verbose, "compare", $"file={LogValue(fileA)} status=start");
    try
    {
        using var readerA = new AudioFileReader(fileA);
        analysisA = MeasureLoudnessWithProgress(readerA, false, Path.GetFileName(fileA), readerA.TotalTime, true);
        Log(verbose, "compare", $"file={LogValue(fileA)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error processing {fileA}: {ex.Message}");
        return 1;
    }

    fileTimer.Restart();
    Log(verbose, "compare", $"file={LogValue(fileB)} status=start");
    try
    {
        using var readerB = new AudioFileReader(fileB);
        analysisB = MeasureLoudnessWithProgress(readerB, false, Path.GetFileName(fileB), readerB.TotalTime, true);
        Log(verbose, "compare", $"file={LogValue(fileB)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error processing {fileB}: {ex.Message}");
        return 1;
    }

    Console.WriteLine("Metric\tFileA\tFileB\tDelta");
    Console.WriteLine($"Integrated LUFS\t{Fmt(analysisA.IntegratedLufs)}\t{Fmt(analysisB.IntegratedLufs)}\t{Fmt(analysisA.IntegratedLufs - analysisB.IntegratedLufs)}");
    Console.WriteLine($"True Peak dBTP\t{Fmt(analysisA.TruePeakDb)}\t{Fmt(analysisB.TruePeakDb)}\t{Fmt(analysisA.TruePeakDb - analysisB.TruePeakDb)}");
    Console.WriteLine($"Momentary Max LUFS\t{Fmt(analysisA.MomentaryMax)}\t{Fmt(analysisB.MomentaryMax)}\t{Fmt(analysisA.MomentaryMax - analysisB.MomentaryMax)}");

    Log(verbose, "compare", $"fileCount=2 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
    return 0;
}

static LoudnessAnalysis MeasureLoudnessWithProgress(AudioFileReader reader, bool showProgress, string fileName, TimeSpan duration, bool quiet)
{
    int channels = reader.WaveFormat.Channels;
    var meter = new LoudnessMeter(reader.WaveFormat.SampleRate, channels);
    var peak = new TruePeakMeter(channels, reader.WaveFormat.SampleRate);

    var bufferFrames = 4096;
    var buffer = new float[bufferFrames * channels];
    int read;
    long totalBytesRead = 0;
    long totalBytes = reader.Length;

    while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
    {
        var span = buffer.AsSpan(0, read);
        meter.AddSamples(span);
        peak.AddSamples(span);

        totalBytesRead += read * sizeof(float);

        if (showProgress && !quiet)
        {
            double percent = Math.Min(99, (int)(100.0 * totalBytesRead / totalBytes));
            Console.Error.Write($"\rProcessing {fileName} ({duration:mm\\:ss}/{duration:mm\\:ss})... {percent}%");
        }
    }

    if (showProgress && !quiet)
    {
        Console.Error.Write($"\rProcessing {fileName} ({duration:mm\\:ss}/{duration:mm\\:ss})... 100%\n");
    }

    return new LoudnessAnalysis(
        meter.IntegratedLufs,
        meter.LoudnessRange,
        peak.TruePeakDb,
        peak.SamplePeakDb,
        meter.MomentaryLufs,
        meter.ShortTermLufs,
        meter.TotalBlockCount,
        meter.GatedBlockCount);
}

static string Fmt(double v) => double.IsNegativeInfinity(v) ? " -inf" : Num(v);

// Fixed one decimal with '.' separator, right-aligned to 7 columns, independent of the machine's culture.
static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(7);

// Mean of the finite values only; -inf when there are none.
static double FiniteMean(IEnumerable<double> values)
{
    var finite = values.Where(double.IsFinite).ToList();
    return finite.Count == 0 ? double.NegativeInfinity : finite.Average();
}

static string SignedLu(double v) => (v >= 0 ? "+" : "") + v.ToString("0.0", CultureInfo.InvariantCulture);

static void Log(bool verbose, string stage, string message)
{
    if (verbose)
        Console.Error.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] {stage} {message}");
}

static string LogValue(string value) => value.Any(char.IsWhiteSpace)
    ? $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""
    : value;

static void PrintUsage()
{
    Console.WriteLine("loudness - EBU R128 / BS.1770 metering for NAudio");
    Console.WriteLine();
    Console.WriteLine(" loudness scan <input.wav> [input2.wav ...] or <directory> [--json] [--quiet] [--verbose]");
    Console.WriteLine(" loudness normalize <input.wav> <output.wav> [targetLufs=-23|spotify|ebu|youtube|podcast] [ceilingDbtp=-1] [--verbose]");
    Console.WriteLine(" loudness compare <fileA.wav> <fileB.wav> [mode] [--verbose]");
}

/// <summary>
/// Custom JSON converter for handling double values that may be negative infinity, serializing them as the string "-inf".
/// </summary>
public class JsonLoudnessConverter : JsonConverter<double>
{
    /// <summary>
    /// Reads a double value from the JSON.
    /// </summary>
    /// <param name="reader">The UTF-8 JSON reader.</param>
    /// <param name="typeToConvert">The type to convert (should be double).</param>
    /// <param name="options">The JSON serializer options.</param>
    /// <returns>The double value read from the JSON.</returns>
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetDouble();

    /// <summary>
    /// Writes a double value to the JSON. If the value is negative infinity, writes the string "-inf"; otherwise, writes the number.
    /// </summary>
    /// <param name="writer">The UTF-8 JSON writer.</param>
    /// <param name="value">The double value to write.</param>
    /// <param name="options">The JSON serializer options.</param>
    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        if (double.IsNegativeInfinity(value))
            writer.WriteStringValue("-inf");
        else
            writer.WriteNumberValue(value);
    }
}
