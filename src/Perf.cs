using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vintagestory.API.Common;

namespace Handy;

// using (Perf.Time("scan")) { ... } for the always-running bits, test builds log counts and timings once a minute,
// Release gets an empty struct that costs nothing
public static class Perf
{
#if TEST_COMMANDS
    private const double ReportEverySeconds = 60;
    private static readonly Dictionary<string, (long total, long max, int count)> times = new();
    private static long lastReport = Stopwatch.GetTimestamp();
    public static ILogger? Log;

    public static Measure Time(string name) => new(name, Stopwatch.GetTimestamp());

    public readonly struct Measure : IDisposable
    {
        private readonly string name;
        private readonly long start;

        public Measure(string name, long start)
        {
            this.name = name;
            this.start = start;
        }

        public void Dispose()
        {
            long now = Stopwatch.GetTimestamp();
            long took = now - start;
            var (total, max, count) = times.GetValueOrDefault(name);
            times[name] = (total + took, Math.Max(max, took), count + 1);
            if (Stopwatch.GetElapsedTime(lastReport, now).TotalSeconds >= ReportEverySeconds) Report(now);
        }
    }

    private static void Report(long now)
    {
        lastReport = now;
        static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        string text = string.Join("; ", times.OrderBy(t => t.Key).Select(t =>
            $"{t.Key} {t.Value.count}x avg {Ms(t.Value.total) / t.Value.count:0.000} ms max {Ms(t.Value.max):0.000} ms"));
        Log?.Notification("Handy perf, last {0:0} s: {1}", ReportEverySeconds, text);
        times.Clear();
    }
#else
    public static Measure Time(string name) => default;

    public readonly struct Measure : IDisposable
    {
        public void Dispose() { }
    }
#endif
}
