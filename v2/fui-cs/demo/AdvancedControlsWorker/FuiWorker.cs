using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;

using FuiCs.Workers;

namespace FuiCs.Demo.AdvancedControlsWorker;

/// <summary>The advanced controls route's worker jobs.</summary>
public static class FuiWorker
{
    public static void Register(WorkerEntries entries) => entries
        .Add("fileProcessorWorker", ProcessFile)
        .Add("largestPrimeCalculatorWorker", input => new LargestPrimeCalculatorJob().Start(input));

    /// <summary>
    /// Copies the page's file: reads it a chunk at a time, writes each chunk back to the page, hashes the bytes with
    /// djb2 and reports the bytes read; completes with the hash, the algorithm and the byte count as JSON. A cancel
    /// takes effect between chunks.
    /// </summary>
    private static async Task ProcessFile(string input)
    {
        using var file = await WorkerFile.ReceiveAsync(input);
        await using var stream = file.File.OpenReadStream();
        var buffer = new byte[file.ChunkBytes];
        var offset = 0L;
        var hash = 5381u;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            if (WorkerRuntime.IsCancelled)
            {
                WorkerRuntime.Fail("cancelled");
                return;
            }
            var chunk = buffer.AsSpan(0, read);
            foreach (var value in chunk)
            {
                hash = (hash << 5) + hash + value;
            }
            file.WriteChunk(chunk);
            offset += read;
            WorkerRuntime.ReportProgress(offset.ToString(CultureInfo.InvariantCulture));
        }
        WorkerRuntime.Complete(string.Create(CultureInfo.InvariantCulture, $"{{\"hash\":{hash},\"algo\":\"djb2\",\"bytes\":{offset}}}"));
    }

    /// <summary>
    /// Searches for primes for five seconds, reporting the elapsed percentage and yielding once a second; a cancel takes
    /// effect at the next yield and fails the job with <c>cancelled:</c> and the percentage reached.
    /// </summary>
    private sealed class LargestPrimeCalculatorJob : WorkerJob
    {
        private static readonly TimeSpan Total = TimeSpan.FromSeconds(5.0);
        private static readonly TimeSpan YieldInterval = TimeSpan.FromSeconds(1.0);
        private const int TimeCheckMask = 127;

        protected override async Task Run()
        {
            var clock = Stopwatch.StartNew();
            var nextYieldAt = YieldInterval;
            var candidate = 2;
            var largestPrime = 2;
            while (true)
            {
                if (IsCancelled)
                {
                    Fail("cancelled:" + Percent(clock.Elapsed).ToString(CultureInfo.InvariantCulture));
                    return;
                }
                var sliceEnd = nextYieldAt < Total ? nextYieldAt : Total;
                var now = clock.Elapsed;
                while (now < sliceEnd)
                {
                    if (IsPrime(candidate))
                    {
                        largestPrime = candidate;
                    }
                    candidate += 1;
                    if ((candidate & TimeCheckMask) == 0)
                    {
                        now = clock.Elapsed;
                    }
                }
                now = clock.Elapsed;
                ReportProgress(Percent(now).ToString(CultureInfo.InvariantCulture));
                if (now >= Total)
                {
                    Complete(largestPrime.ToString(CultureInfo.InvariantCulture));
                    return;
                }
                nextYieldAt += YieldInterval;
                if (nextYieldAt > Total)
                {
                    nextYieldAt = Total;
                }
                await YieldAsync();
            }
        }

        private static int Percent(TimeSpan elapsed) =>
            elapsed <= TimeSpan.Zero ? 0 : elapsed >= Total ? 100 : (int)(elapsed.TotalMilliseconds * 100.0 / Total.TotalMilliseconds);

        private static bool IsPrime(int value)
        {
            if (value < 2)
            {
                return false;
            }
            if (value == 2)
            {
                return true;
            }
            if ((value & 1) == 0)
            {
                return false;
            }
            for (var divisor = 3; divisor <= value / divisor; divisor += 2)
            {
                if (value % divisor == 0)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
