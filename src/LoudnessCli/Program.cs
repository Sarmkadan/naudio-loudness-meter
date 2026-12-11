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

public static class Program
{
    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the CLI with the given arguments, writing results to <paramref name="stdout"/> and
    /// diagnostics to <paramref name="stderr"/>. Returns the process exit code.
    /// </summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
        {
            PrintUsage(stdout);
            return 0;
        }

        switch (args[0])
        {
            case "scan":
                return Scan(args.Skip(1).ToArray(), stdout, stderr);
            case "normalize":
                return Normalize(args.Skip(1).ToArray(), stdout, stderr);
            case "compare":
                return Compare(args.Skip(1).ToArray(), stdout, stderr);
            default:
                stderr.WriteLine($"Unknown command '{args[0]}'.");
                PrintUsage(stdout);
                return 1;
        }
    }

    private static int Scan(string[] a, TextWriter stdout, TextWriter stderr)
    {
        var commandTimer = Stopwatch.StartNew();
        bool verbose = a.Contains("--verbose");
        var inputs = a.Where(arg => arg != "--json" && arg != "--quiet" && arg != "--verbose").ToArray();

        if (inputs.Length < 1)
        {
            stderr.WriteLine("usage: loudness scan <input.wav> [input2.wav ...] or <directory> [--json] [--quiet] [--verbose]");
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
                stderr.WriteLine($"File not found: {arg}");
                Log(verbose, stderr, "scan", $"file={LogValue(arg)} status=skipped reason=not-found");
            }
        }

        if (files.Count == 0)
        {
            stderr.WriteLine("No files found.");
            Log(verbose, stderr, "scan", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
            return 1;
        }

        var results = new List<(string Key, string FilePath, LoudnessAnalysis Analysis)>();
        foreach (var (key, file) in files)
        {
            var fileTimer = Stopwatch.StartNew();
            Log(verbose, stderr, "scan", $"file={LogValue(file)} status=start");
            try
            {
                using var reader = new AudioFileReader(file);
                var duration = reader.TotalTime;
                var showProgress = !quiet && duration.TotalSeconds > 10;

                if (showProgress)
                {
                    stderr.Write($"Processing {Path.GetFileName(file)} ({duration:mm\\:ss}/{duration:mm\\:ss})... 0%");
                }

                // Measure loudness with progress tracking
                IProgress<double>? progress = showProgress
                    ? new SyncProgress(p => stderr.Write($"\rProcessing {Path.GetFileName(file)} ({duration:mm\\:ss}/{duration:mm\\:ss})... {Math.Min(99, (int)(p * 100))}%"))
                    : null;
                var result = reader.MeasureLoudness(progress: progress);
                results.Add((key, file, result));

                if (showProgress)
                {
                    stderr.Write($"\rProcessing {Path.GetFileName(file)} ({duration:mm\\:ss}/{duration:mm\\:ss})... 100%\n");
                }

                Log(verbose, stderr, "scan", $"file={LogValue(file)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
            }
            catch (Exception ex)
            {
                failed++;
                stderr.WriteLine($"Error processing {file}: {ex.Message}");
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
            stdout.WriteLine(JsonSerializer.Serialize(jsonObject, options));
        }
        else
        {
            stdout.WriteLine("File\tIntegrated LUFS\tLoudness Range LU\tTrue Peak dBTP");
            foreach (var (_, filePath, result) in results)
            {
                stdout.WriteLine($"{Path.GetFileName(filePath)}\t{Fmt(result.IntegratedLufs)}\t{Num(result.LoudnessRange)}\t{Fmt(result.TruePeakDb)}");
            }
            if (results.Count > 0)
            {
                // Silent files report -inf LUFS/dBTP; leave them out of the averages so one
                // silent file does not turn the whole summary into -inf.
                var analyses = results.Select(r => r.Analysis).ToList();
                stdout.WriteLine($"Summary\t{Fmt(FiniteMean(analyses.Select(a => a.IntegratedLufs)))}\t{Num(analyses.Average(a => a.LoudnessRange))}\t{Fmt(FiniteMean(analyses.Select(a => a.TruePeakDb)))}");
            }
        }
        Log(verbose, stderr, "scan", $"fileCount={files.Count} totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        return failed > 0 ? 1 : 0;
    }

    private static int Normalize(string[] a, TextWriter stdout, TextWriter stderr)
    {
        var commandTimer = Stopwatch.StartNew();
        bool verbose = a.Contains("--verbose");
        var positional = a.Where(arg => arg != "--verbose").ToArray();

        if (positional.Length < 2)
        {
            stderr.WriteLine("usage: loudness normalize <input.wav> <output.wav> [targetLufs=-23|spotify|ebu|youtube|podcast] [ceilingDbtp=-1] [--verbose]");
            return 1;
        }

        string input = positional[0], output = positional[1];

        if (!File.Exists(input))
        {
            Log(verbose, stderr, "normalize", $"file={LogValue(input)} status=skipped reason=not-found");
            Log(verbose, stderr, "normalize", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
            stderr.WriteLine($"File not found: {input}");
            return 1;
        }

        double target = -23.0;
        if (positional.Length > 2 && !CliArguments.TryParseTarget(positional[2], out target))
        {
            stderr.WriteLine($"Invalid target: '{positional[2]}'. Must be a finite number or one of: spotify, ebu, youtube, podcast.");
            return 1;
        }

        double ceiling = -1.0;
        if (positional.Length > 3 && !CliArguments.TryParseFinite(positional[3], out ceiling))
        {
            stderr.WriteLine($"Invalid ceiling: '{positional[3]}'. Must be a finite number in dBTP, e.g. -1.");
            return 1;
        }

        var fileTimer = Stopwatch.StartNew();
        Log(verbose, stderr, "normalize", $"file={LogValue(input)} status=start");
        double gain;
        using (var probe = new AudioFileReader(input))
        {
            var measured = probe.ToSampleProvider().MeasureLoudness();
            gain = measured.GainToReach(target);
            stdout.WriteLine($"Measured {Fmt(measured.IntegratedLufs)} LUFS -> applying {SignedLu(gain)} LU");
        }

        using (var reader = new AudioFileReader(input))
        {
            var normalized = new LoudnessNormalizingSampleProvider(
                reader.ToSampleProvider(), gain, ceiling);
            WaveFileWriter.CreateWaveFile16(output, normalized);
        }

        stdout.WriteLine($"Wrote {output}");
        Log(verbose, stderr, "normalize", $"file={LogValue(input)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
        Log(verbose, stderr, "normalize", $"fileCount=1 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        return 0;
    }

    private static int Compare(string[] a, TextWriter stdout, TextWriter stderr)
    {
        var commandTimer = Stopwatch.StartNew();
        bool verbose = a.Contains("--verbose");
        var positional = a.Where(arg => arg != "--verbose").ToArray();

        // Expected: compare <fileA.wav> <fileB.wav> [mode]
        if (positional.Length < 2)
        {
            stderr.WriteLine("usage: loudness compare <fileA.wav> <fileB.wav> [mode] [--verbose]");
            return 1;
        }

        string fileA = positional[0];
        string fileB = positional[1];
        // mode argument is currently unused; kept for future extension
        // string mode = a.Length > 2 ? a[2] : "all";

        if (!File.Exists(fileA))
        {
            Log(verbose, stderr, "compare", $"file={LogValue(fileA)} status=skipped reason=not-found");
            Log(verbose, stderr, "compare", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
            stderr.WriteLine($"File not found: {fileA}");
            return 1;
        }

        if (!File.Exists(fileB))
        {
            Log(verbose, stderr, "compare", $"file={LogValue(fileB)} status=skipped reason=not-found");
            Log(verbose, stderr, "compare", $"fileCount=0 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
            stderr.WriteLine($"File not found: {fileB}");
            return 1;
        }

        LoudnessAnalysis analysisA;
        LoudnessAnalysis analysisB;

        var fileTimer = Stopwatch.StartNew();
        Log(verbose, stderr, "compare", $"file={LogValue(fileA)} status=start");
        try
        {
            using var readerA = new AudioFileReader(fileA);
            analysisA = readerA.MeasureLoudness();
            Log(verbose, stderr, "compare", $"file={LogValue(fileA)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            stderr.WriteLine($"Error processing {fileA}: {ex.Message}");
            return 1;
        }

        fileTimer.Restart();
        Log(verbose, stderr, "compare", $"file={LogValue(fileB)} status=start");
        try
        {
            using var readerB = new AudioFileReader(fileB);
            analysisB = readerB.MeasureLoudness();
            Log(verbose, stderr, "compare", $"file={LogValue(fileB)} status=complete durationMs={fileTimer.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            stderr.WriteLine($"Error processing {fileB}: {ex.Message}");
            return 1;
        }

        stdout.WriteLine("Metric\tFileA\tFileB\tDelta");
        stdout.WriteLine($"Integrated LUFS\t{Fmt(analysisA.IntegratedLufs)}\t{Fmt(analysisB.IntegratedLufs)}\t{Fmt(analysisA.IntegratedLufs - analysisB.IntegratedLufs)}");
        stdout.WriteLine($"True Peak dBTP\t{Fmt(analysisA.TruePeakDb)}\t{Fmt(analysisB.TruePeakDb)}\t{Fmt(analysisA.TruePeakDb - analysisB.TruePeakDb)}");
        stdout.WriteLine($"Momentary Max LUFS\t{Fmt(analysisA.MomentaryMax)}\t{Fmt(analysisB.MomentaryMax)}\t{Fmt(analysisA.MomentaryMax - analysisB.MomentaryMax)}");

        Log(verbose, stderr, "compare", $"fileCount=2 totalElapsedMs={commandTimer.ElapsedMilliseconds}");
        return 0;
    }

    private static string Fmt(double v) => double.IsNegativeInfinity(v) ? " -inf" : Num(v);

    // Fixed one decimal with '.' separator, right-aligned to 7 columns, independent of the machine's culture.
    private static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(7);

    // Mean of the finite values only; -inf when there are none.
    private static double FiniteMean(IEnumerable<double> values)
    {
        var finite = values.Where(double.IsFinite).ToList();
        return finite.Count == 0 ? double.NegativeInfinity : finite.Average();
    }

    private static string SignedLu(double v) => (v >= 0 ? "+" : "") + v.ToString("0.0", CultureInfo.InvariantCulture);

    private static void Log(bool verbose, TextWriter stderr, string stage, string message)
    {
        if (verbose)
            stderr.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] {stage} {message}");
    }

    private static string LogValue(string value) => value.Any(char.IsWhiteSpace)
        ? $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""
        : value;

    private static void PrintUsage(TextWriter stdout)
    {
        stdout.WriteLine("loudness - EBU R128 / BS.1770 metering for NAudio");
        stdout.WriteLine();
        stdout.WriteLine(" loudness scan <input.wav> [input2.wav ...] or <directory> [--json] [--quiet] [--verbose]");
        stdout.WriteLine(" loudness normalize <input.wav> <output.wav> [targetLufs=-23|spotify|ebu|youtube|podcast] [ceilingDbtp=-1] [--verbose]");
        stdout.WriteLine(" loudness compare <fileA.wav> <fileB.wav> [mode] [--verbose]");
    }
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

// Runs the callback on the calling thread. Progress<T> posts to the thread pool, which can
// reorder the progress writes and the final line on stderr.
internal sealed class SyncProgress(Action<double> callback) : IProgress<double>
{
    public void Report(double value) => callback(value);
}
