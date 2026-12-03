using System.Diagnostics;
using System.Security.Cryptography;
using P2PMessenger.Core.Copy;
using P2PMessenger.Core.Crypto;
using P2PMessenger.Core.Discovery;
using P2PMessenger.Core.Groups;
using P2PMessenger.Core.Identity;
using P2PMessenger.Core.Messages;
using P2PMessenger.Core.Sessions;
using P2PMessenger.Core.Tests.Sessions;

namespace P2PMessenger.Core.Tests.Crypto;

[Trait("Category", "Benchmark")]
public sealed class CryptoBenchmarkTests
{
    public const string BenchmarkVariable = "P2PM_CRYPTO_BENCH";

    [Fact(Timeout = 120_000)]
    public void Primitives_Benchmark_LatencyAndThroughput()
    {
        RequireBenchmarkEnabled();

        var edKeyGen = MeasureMicros(100, 1_000, static () =>
        {
            using var kp = Ed25519KeyPair.Create();
        });
        WriteLine($"Ed25519.KeyGen: median={edKeyGen.MedianUs:F2} us, p95={edKeyGen.P95Us:F2} us, mean={edKeyGen.MeanUs:F2} us, ops/s={1_000_000.0 / edKeyGen.MedianUs:F0}");

        using var edKey = Ed25519KeyPair.Create();
        var msg64 = RandomNumberGenerator.GetBytes(64);
        var msg1024 = RandomNumberGenerator.GetBytes(1_024);
        var sig64 = edKey.Sign(msg64);
        var sig1024 = edKey.Sign(msg1024);

        var edSign64 = MeasureMicros(100, 1_000, () => edKey.Sign(msg64));
        var edSign1024 = MeasureMicros(100, 1_000, () => edKey.Sign(msg1024));
        var edVerify64 = MeasureMicros(100, 1_000, () => Assert.True(edKey.PublicKey.Verify(msg64, sig64)));
        var edVerify1024 = MeasureMicros(100, 1_000, () => Assert.True(edKey.PublicKey.Verify(msg1024, sig1024)));
        WriteLine($"Ed25519.Sign(64B): median={edSign64.MedianUs:F2} us, p95={edSign64.P95Us:F2} us, ops/s={1_000_000.0 / edSign64.MedianUs:F0}");
        WriteLine($"Ed25519.Sign(1024B): median={edSign1024.MedianUs:F2} us, p95={edSign1024.P95Us:F2} us, ops/s={1_000_000.0 / edSign1024.MedianUs:F0}");
        WriteLine($"Ed25519.Verify(64B): median={edVerify64.MedianUs:F2} us, p95={edVerify64.P95Us:F2} us, ops/s={1_000_000.0 / edVerify64.MedianUs:F0}");
        WriteLine($"Ed25519.Verify(1024B): median={edVerify1024.MedianUs:F2} us, p95={edVerify1024.P95Us:F2} us, ops/s={1_000_000.0 / edVerify1024.MedianUs:F0}");

        var xKeyGen = MeasureMicros(100, 1_000, static () =>
        {
            using var kp = X25519KeyPair.Create();
        });
        WriteLine($"X25519.KeyGen: median={xKeyGen.MedianUs:F2} us, p95={xKeyGen.P95Us:F2} us, ops/s={1_000_000.0 / xKeyGen.MedianUs:F0}");

        using var aliceX = X25519KeyPair.Create();
        using var bobX = X25519KeyPair.Create();
        Assert.True(bobX.PublicKey.TryImportNsec(out var bobPub));
        var shared = new byte[X25519Agreement.OutputLength];
        var xAgree = MeasureMicros(100, 1_000, () => Assert.True(X25519Agreement.TryAgree(aliceX.NsecKey, bobPub, shared)));
        WriteLine($"X25519.Agree: median={xAgree.MedianUs:F2} us, p95={xAgree.P95Us:F2} us, ops/s={1_000_000.0 / xAgree.MedianUs:F0}");

        int[] hashSizes = [64, 1_024, 16_384];
        foreach (var size in hashSizes)
        {
            var payload = RandomNumberGenerator.GetBytes(size);
            var b2 = MeasureMicros(200, 5_000, () => Digests.Blake2b256(payload));
            var s3 = MeasureMicros(200, 5_000, () => Digests.Sha3256(payload));
            WriteLine($"BLAKE2b-256({size}B): median={b2.MedianUs:F2} us, p95={b2.P95Us:F2} us, throughput={MegabytesPerSecond(size, b2.MedianUs):F1} MB/s");
            WriteLine($"SHA3-256({size}B): median={s3.MedianUs:F2} us, p95={s3.P95Us:F2} us, throughput={MegabytesPerSecond(size, s3.MedianUs):F1} MB/s");
        }

        var fp = MeasureMicros(100, 2_000, () => Fingerprint.Of(edKey.PublicKey));
        var onion = MeasureMicros(100, 2_000, () => OnionAddress.FromPublicKey(edKey.PublicKey));
        WriteLine($"Fingerprint.Of: median={fp.MedianUs:F2} us, p95={fp.P95Us:F2} us");
        WriteLine($"OnionAddress.FromPublicKey: median={onion.MedianUs:F2} us, p95={onion.P95Us:F2} us");
    }

    [Fact(Timeout = 120_000)]
    public void HandshakesAndAead_Benchmark_LatencyAndThroughput()
    {
        RequireBenchmarkEnabled();

        using var peers = SessionPeers.CreateRandom();
        var kk = MeasureMicros(20, 200, () =>
        {
            var (alice, bob) = peers.ConnectConfirmed();
            alice.Dispose();
            bob.Dispose();
        });
        WriteLine($"Noise_KK.FullHandshake+Confirm: median={kk.MedianUs / 1_000.0:F3} ms, p95={kk.P95Us / 1_000.0:F3} ms, ops/s={1_000_000.0 / kk.MedianUs:F0}");

        using var pcKey = X25519KeyPair.Create();
        var psk = RandomNumberGenerator.GetBytes(32);
        Assert.True(Ipv4Address.TryCreate(192, 168, 1, 10, out var addr));
        var pairing = CopyPairingCode.Create(pcKey.PublicKey, psk, 50000, [addr]);
        var nkpsk0 = MeasureMicros(20, 200, () =>
        {
            using var initiator = CopyInitiator.Start(pairing);
            Assert.True(CopyResponder.TryAccept(pcKey, pairing, initiator.FirstMessage, out var responder, out var response));
            Assert.True(initiator.TryFinish(response, out var phoneSession));
            using (phoneSession)
            using (responder)
            {
                var readyFrame = phoneSession.WriteFrame(CopyReady.Instance);
                Assert.True(responder.TryReadFrame(readyFrame.AsSpan(CopyFrame.HeaderLength), out _));
            }
        });
        WriteLine($"Noise_NKpsk0.FullHandshake+Confirm: median={nkpsk0.MedianUs / 1_000.0:F3} ms, p95={nkpsk0.P95Us / 1_000.0:F3} ms, ops/s={1_000_000.0 / nkpsk0.MedianUs:F0}");

        var (aliceSession, bobSession) = peers.ConnectConfirmed();
        using (aliceSession)
        using (bobSession)
        {
            int[] transportSizes = [64, 512, 2_048, 16_000];
            var writtenAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
            long seq = 1;
            foreach (var size in transportSizes)
            {
                Assert.True(TextMessage.TryCreate(MessageId.Create(), seq++, writtenAt, new string('x', size), out var textMsg));
                var stats = MeasureMicros(100, 2_000, () =>
                {
                    var frame = aliceSession.WriteFrame(textMsg);
                    Assert.True(bobSession.TryReadFrame(frame.AsSpan(Frame.HeaderLength), out _));
                });
                WriteLine($"Noise_KK.Encrypt+Decrypt({size}B): median={stats.MedianUs:F2} us, p95={stats.P95Us:F2} us, throughput={MegabytesPerSecond(size, stats.MedianUs):F1} MB/s");
            }
        }

        using var groupKey = GroupKey.Create();
        var groupId = GroupId.Create();
        using var author = KeySet.Create();
        int[] groupSizes = [64, 1_024, 16_000];
        var groupTime = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
        foreach (var size in groupSizes)
        {
            Assert.True(GroupText.TryCreate(MessageId.Create(), 1, groupTime, new string('g', size), out var gText));
            var sealedMsg = GroupMessage.Seal(groupKey, groupId, 1, author, gText);
            var sealStats = MeasureMicros(50, 500, () => GroupMessage.Seal(groupKey, groupId, 1, author, gText));
            var openStats = MeasureMicros(50, 500, () => Assert.True(sealedMsg.TryOpen(groupKey, out _)));
            WriteLine($"GroupMessage.Seal({size}B): median={sealStats.MedianUs:F2} us, p95={sealStats.P95Us:F2} us, throughput={MegabytesPerSecond(size, sealStats.MedianUs):F1} MB/s");
            WriteLine($"GroupMessage.Verify+Open({size}B): median={openStats.MedianUs:F2} us, p95={openStats.P95Us:F2} us, throughput={MegabytesPerSecond(size, openStats.MedianUs):F1} MB/s");
        }
    }

    [Fact(Timeout = 120_000)]
    public void Scaling_Benchmark_ConnectionHintAndAnnouncementComplexity()
    {
        RequireBenchmarkEnabled();

        using var own = KeySet.Create();
        var keySets = new List<KeySet>(500);
        var contacts = new List<SessionContact>(500);
        try
        {
            for (var index = 0; index < 500; index++)
            {
                var peer = KeySet.Create();
                keySets.Add(peer);
                Assert.True(SessionContact.TryCreate(own, peer.IdentityKey, peer.StaticKey, out var contact));
                contacts.Add(contact);
            }

            var unknownHint = RandomNumberGenerator.GetBytes(ConnectionHint.Length);
            var unknownAnnouncement = RandomNumberGenerator.GetBytes(Announcement.Length);
            unknownAnnouncement[Announcement.NonceLength] = 0xC0;
            unknownAnnouncement[Announcement.NonceLength + 1] = 0x01;

            int[] counts = [10, 50, 100, 500];
            double hint50 = 0;
            double hint500 = 0;
            double ann50 = 0;
            double ann500 = 0;

            foreach (var count in counts)
            {
                var slice = contacts.GetRange(0, count);
                var hintStats = MeasureMicros(20, 300, () => Assert.False(ConnectionHint.TryIdentify(unknownHint, slice, out _)));
                var annStats = MeasureMicros(10, 100, () => Assert.False(Announcement.TryRecognize(unknownAnnouncement, slice, out _, out _)));
                WriteLine($"ConnectionHint.UnknownCaller(N={count}): median={hintStats.MedianUs:F2} us, p95={hintStats.P95Us:F2} us, per-contact={hintStats.MedianUs / count:F3} us");
                WriteLine($"Announcement.UnknownBeacon(N={count}): median={annStats.MedianUs:F2} us, p95={annStats.P95Us:F2} us, per-contact={annStats.MedianUs / count:F3} us");

                if (count == 50)
                {
                    hint50 = hintStats.MedianUs;
                    ann50 = annStats.MedianUs;
                }
                else if (count == 500)
                {
                    hint500 = hintStats.MedianUs;
                    ann500 = annStats.MedianUs;
                }
            }

            Assert.True(hint500 > hint50);
            Assert.True(ann500 > ann50);
        }
        finally
        {
            foreach (var contact in contacts)
            {
                contact.Dispose();
            }

            foreach (var keySet in keySets)
            {
                keySet.Dispose();
            }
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
