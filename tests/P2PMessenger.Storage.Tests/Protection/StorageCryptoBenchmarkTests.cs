using System.Diagnostics;
using System.Security.Cryptography;
using P2PMessenger.Core.Identity;
using P2PMessenger.Storage.Protection;
using P2PMessenger.Storage.Repositories;
using P2PMessenger.Storage.Tests.Repositories;

namespace P2PMessenger.Storage.Tests.Protection;

[Trait("Category", "Benchmark")]
public sealed class StorageCryptoBenchmarkTests
{
    public const string BenchmarkVariable = "P2PM_CRYPTO_BENCH";

    [Fact(Timeout = 120_000)]
    public void RecordKeys_Benchmark_LatencyAndThroughput()
    {
        RequireBenchmarkEnabled();

        var dataKey = RandomNumberGenerator.GetBytes(RecordKeys.DataKeyLength);
        using var keys = RecordKeys.Derive(dataKey);
        var location = new RecordLocation("message", "text_enc", 1);

        int[] sizes = [64, 256, 1_024, 4_096, 16_384];
        foreach (var size in sizes)
        {
            var plaintext = RandomNumberGenerator.GetBytes(size);
            var sealedValue = keys.Seal(location, plaintext);
            var sealStats = MeasureMicros(100, 2_000, () => keys.Seal(location, plaintext));
            var openStats = MeasureMicros(100, 2_000, () => Assert.True(keys.TryOpen(location, sealedValue, out _)));
            WriteLine($"RecordKeys.Seal({size}B): median={sealStats.MedianUs:F2} us, p95={sealStats.P95Us:F2} us, throughput={MegabytesPerSecond(size, sealStats.MedianUs):F1} MB/s");
            WriteLine($"RecordKeys.TryOpen({size}B): median={openStats.MedianUs:F2} us, p95={openStats.P95Us:F2} us, throughput={MegabytesPerSecond(size, openStats.MedianUs):F1} MB/s");
        }

        var lookupInput = RandomNumberGenerator.GetBytes(32);
        var lookupStats = MeasureMicros(200, 5_000, () => keys.Lookup(LookupDomain.IdentityKey, lookupInput));
        WriteLine($"RecordKeys.Lookup(32B): median={lookupStats.MedianUs:F2} us, p95={lookupStats.P95Us:F2} us, ops/s={1_000_000.0 / lookupStats.MedianUs:F0}");
    }

    [Fact(Timeout = 120_000)]
    public void Argon2id_Benchmark_ParameterSweepAndFormat2Wrap()
    {
        RequireBenchmarkEnabled();

        var dataKey = RandomNumberGenerator.GetBytes(RecordKeys.DataKeyLength);
        const string Passphrase = "benchmark passphrase 12+";
        (string Label, PassphraseKdf Kdf)[] profiles =
        [
            ("16 MiB / 2 passes", new(16_384, 2)),
            ("64 MiB / 2 passes (libsodium interactive)", new(65_536, 2)),
            ("64 MiB / 3 passes (P2PMessenger default)", PassphraseKdf.Default),
            ("128 MiB / 3 passes", new(131_072, 3)),
            ("256 MiB / 3 passes (libsodium moderate)", new(262_144, 3)),
        ];

        var output = new byte[RecordKeys.DataKeyLength];
        foreach (var (label, kdf) in profiles)
        {
            var wrapped = PassphraseKeyWrap.Wrap(dataKey, Passphrase, kdf);
            var stats = MeasureMicros(1, 5, () => Assert.Equal(PassphraseUnwrapOutcome.Succeeded, PassphraseKeyWrap.TryUnwrap(wrapped, Passphrase, output)));
            var medianMs = stats.MedianUs / 1_000.0;
            var guessesPerSec = 1_000.0 / medianMs;
            WriteLine($"Argon2id[{label}]: median={medianMs:F2} ms, mean={stats.MeanUs / 1_000.0:F2} ms, single-core={guessesPerSec:F2} guesses/s");
        }

        var share = RandomNumberGenerator.GetBytes(PassphraseKeyWrap.ShareLength);
        var protectedShare = RandomNumberGenerator.GetBytes(64);
        var format2 = PassphraseKeyWrap.Wrap(dataKey, Passphrase, PassphraseKdf.Default, DataKeyProtection.WindowsDpapi, share, protectedShare);
        var f2Stats = MeasureMicros(1, 5, () => Assert.Equal(PassphraseUnwrapOutcome.Succeeded, PassphraseKeyWrap.TryUnwrap(format2, Passphrase, share, output)));
        WriteLine($"PassphraseKeyWrap.Format2(64 MiB / 3 passes): median={f2Stats.MedianUs / 1_000.0:F2} ms, mean={f2Stats.MeanUs / 1_000.0:F2} ms");
    }

    [Fact(Timeout = 120_000)]
    public async Task DatabaseStartup_Benchmark_FullValidationScaling()
    {
        RequireBenchmarkEnabled();

        var cancellationToken = TestContext.Current.CancellationToken;
        int[] messageCounts = [100, 500, 2_000];
        var ticksToMs = 1_000.0 / Stopwatch.Frequency;

        foreach (var count in messageCounts)
        {
            await using var fixture = await StorageFixture.OpenAsync(cancellationToken);
            using var user = KeySet.Create();
            using var bob = KeySet.Create();
            Assert.True(await fixture.Data.Identity.TryCreateAsync(user, Samples.Name("Alice"), cancellationToken));
            await fixture.Data.Contacts.SaveAsync(Samples.Contact(bob, "Bob", StoredContactStatus.Confirmed, keyChecked: true), cancellationToken);

            for (var i = 1; i <= count; i++)
            {
                await fixture.Data.Messages.AddAsync(
                    Samples.Message(bob.IdentityKey, StoredMessageDirection.Outgoing, i, "Encrypted message payload for startup benchmark", i),
                    cancellationToken);
            }

            var dataKey = Samples.DataKey();
            var samples = new double[3];
            for (var run = 0; run < 3; run++)
            {
                await fixture.ReopenAsync(dataKey, cancellationToken);
                var start = Stopwatch.GetTimestamp();
                await fixture.LoadEverythingAsync(cancellationToken);
                samples[run] = (Stopwatch.GetTimestamp() - start) * ticksToMs;
            }

            Array.Sort(samples);
            var medianMs = samples[1];
            WriteLine($"DatabaseStartup.LoadEverything(M={count}): median={medianMs:F2} ms, per-message={medianMs * 1_000.0 / count:F2} us");
        }
    }

    private static void RequireBenchmarkEnabled() =>
        Assert.SkipUnless(
            string.Equals(Environment.GetEnvironmentVariable(BenchmarkVariable), "1", StringComparison.Ordinal),
            "Set P2PM_CRYPTO_BENCH=1 to run cryptographic performance benchmarks.");

    private static (double MedianUs, double P95Us, double MeanUs) MeasureMicros(int warmup, int iterations, Action action)
    {
        for (var i = 0; i < warmup; i++)
        {
            action();
        }

        var samples = new double[iterations];
        var ticksToMicros = 1_000_000.0 / Stopwatch.Frequency;
        double sum = 0;
        for (var i = 0; i < iterations; i++)
        {
            var start = Stopwatch.GetTimestamp();
            action();
            var elapsedUs = (Stopwatch.GetTimestamp() - start) * ticksToMicros;
            samples[i] = elapsedUs;
            sum += elapsedUs;
        }

        Array.Sort(samples);
        var median = samples[iterations / 2];
        var p95 = samples[(int)(iterations * 0.95)];
        return (median, p95, sum / iterations);
    }

    private static double MegabytesPerSecond(int bytes, double micros) =>
        micros > 0 ? bytes / micros : 0;

    private static void WriteLine(FormattableString message) =>
        TestContext.Current.TestOutputHelper?.WriteLine(FormattableString.Invariant(message));
}
