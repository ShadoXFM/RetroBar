using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RetroBar.Utilities
{
    /// <summary>
    /// A speed test of the connection, run when the user asks for it (the button of the network widget): the latency, then what the line takes in,
    /// then what it sends out. It uses the public test files of Cloudflare's speed test (speed.cloudflare.com): downloads of a size that is asked
    /// for, and a place to send data to. Nothing else is sent: no identifier, and the data of the upload is noise.
    /// </summary>
    internal static class SpeedTest
    {
        public enum Phase
        {
            Latency,
            Download,
            Upload,
        }

        public sealed record Result(double DownBitsPerSecond, double UpBitsPerSecond, double LatencyMs, DateTime Time);

        private static readonly HttpClient Client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        private const string DownloadUrl = "https://speed.cloudflare.com/__down?bytes=";
        private const string UploadUrl = "https://speed.cloudflare.com/__up";

        private const int Streams = 4;
        private static readonly TimeSpan DownloadTime = TimeSpan.FromSeconds(7);
        private static readonly TimeSpan UploadTime = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(1);

        /// <summary>Runs the test. <paramref name="progress"/> gets the phase and the speed so far (bits per second; the latency in ms in the first phase).</summary>
        public static async Task<Result> RunAsync(IProgress<(Phase Phase, double Value)> progress, CancellationToken cancel)
        {
            double latency = await MeasureLatencyAsync(cancel);
            progress?.Report((Phase.Latency, latency));

            double down = await MeasureDownloadAsync(progress, cancel);
            double up = await MeasureUploadAsync(progress, cancel);
            return new Result(down, up, latency, DateTime.Now);
        }

        // The time to the first byte of an empty answer, a few times over one connection: the least is taken (the first one has the connection to make).
        private static async Task<double> MeasureLatencyAsync(CancellationToken cancel)
        {
            var times = new List<double>();
            for (int i = 0; i < 6; i++)
            {
                var watch = Stopwatch.StartNew();
                using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl + "0");
                using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                await response.Content.ReadAsByteArrayAsync(cancel);
                watch.Stop();
                if (i > 0)
                {
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
            }

            return times.Min();
        }

        private static async Task<double> MeasureDownloadAsync(IProgress<(Phase, double)> progress, CancellationToken cancel)
        {
            long bytes = 0;
            long counted = 0;
            var clock = Stopwatch.StartNew();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stop.CancelAfter(DownloadTime);

            async Task Stream()
            {
                var buffer = new byte[64 * 1024];
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        using var request = new HttpRequestMessage(HttpMethod.Get, DownloadUrl + "50000000");
                        using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                        response.EnsureSuccessStatusCode();
                        using Stream body = await response.Content.ReadAsStreamAsync(stop.Token);
                        int read;
                        while ((read = await body.ReadAsync(buffer, stop.Token)) > 0)
                        {
                            Interlocked.Add(ref bytes, read);
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    // The time is up.
                }
            }

            Task[] streams = Enumerable.Range(0, Streams).Select(_ => Stream()).ToArray();

            // What came in after the first second (the connections' start is slow), over the time since then.
            long atWarmup = 0;
            TimeSpan warmupAt = TimeSpan.Zero;
            while (!streams.All(t => t.IsCompleted))
            {
                await Task.Delay(150, CancellationToken.None);
                cancel.ThrowIfCancellationRequested();
                if (warmupAt == TimeSpan.Zero && clock.Elapsed >= Warmup)
                {
                    warmupAt = clock.Elapsed;
                    atWarmup = Interlocked.Read(ref bytes);
                }

                if (warmupAt != TimeSpan.Zero)
                {
                    double seconds = (clock.Elapsed - warmupAt).TotalSeconds;
                    if (seconds > 0.2)
                    {
                        progress?.Report((Phase.Download, (Interlocked.Read(ref bytes) - atWarmup) * 8 / seconds));
                    }
                }
            }

            await Task.WhenAll(streams);
            counted = Interlocked.Read(ref bytes) - atWarmup;
            double elapsed = (clock.Elapsed - warmupAt).TotalSeconds;
            return elapsed > 0 ? counted * 8 / elapsed : 0;
        }

        private static async Task<double> MeasureUploadAsync(IProgress<(Phase, double)> progress, CancellationToken cancel)
        {
            long bytes = 0;
            var clock = Stopwatch.StartNew();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stop.CancelAfter(UploadTime);

            // Noise (not compressible, so a compressing link cannot make the line seem faster than it is).
            var chunk = new byte[1_000_000];
            new Random(12345).NextBytes(chunk);

            async Task Stream()
            {
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        using var content = new ByteArrayContent(chunk);
                        using HttpResponseMessage response = await Client.PostAsync(UploadUrl, content, stop.Token);
                        response.EnsureSuccessStatusCode();
                        Interlocked.Add(ref bytes, chunk.Length);
                    }
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                }
            }

            Task[] streams = Enumerable.Range(0, 3).Select(_ => Stream()).ToArray();
            while (!streams.All(t => t.IsCompleted))
            {
                await Task.Delay(150, CancellationToken.None);
                cancel.ThrowIfCancellationRequested();
                double seconds = clock.Elapsed.TotalSeconds;
                if (seconds > 0.5)
                {
                    progress?.Report((Phase.Upload, Interlocked.Read(ref bytes) * 8 / seconds));
                }
            }

            await Task.WhenAll(streams);
            double elapsed = clock.Elapsed.TotalSeconds;
            return elapsed > 0 ? Interlocked.Read(ref bytes) * 8 / elapsed : 0;
        }
    }
}
