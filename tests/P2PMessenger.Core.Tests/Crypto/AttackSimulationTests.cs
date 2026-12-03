using System.Security.Cryptography;
using P2PMessenger.Core.Contacts;
using P2PMessenger.Core.Groups;
using P2PMessenger.Core.Identity;
using P2PMessenger.Core.Messages;
using P2PMessenger.Core.Sessions;
using P2PMessenger.Core.Tests.Sessions;

namespace P2PMessenger.Core.Tests.Crypto;

public sealed class AttackSimulationTests
{
    [Fact]
    public void NoiseSession_IdenticalPlaintexts_ProduceDistinctCiphertextsAndUniformFrameSizes()
    {
        using var peers = SessionPeers.CreateRandom();
        var (alice, bob) = peers.ConnectConfirmed();
        using (alice)
        using (bob)
        {
            var seenFrames = new HashSet<string>(StringComparer.Ordinal);
            var writtenAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
            for (var sequence = 1; sequence <= 32; sequence++)
            {
                Assert.True(TextMessage.TryCreate(MessageId.Create(), sequence, writtenAt, "identical secret", out var message));
                var frame = alice.WriteFrame(message);
                Assert.Equal(274, frame.Length);
                Assert.True(seenFrames.Add(Convert.ToHexStringLower(frame)));
                Assert.True(bob.TryReadFrame(frame.AsSpan(Frame.HeaderLength), out var received));
                Assert.Equal(message, received);
            }

            Assert.Equal(32, seenFrames.Count);

            var keepAliveFrame = alice.WriteFrame(KeepAlive.Instance);
            var ackFrame = alice.WriteFrame(Acknowledgement.Create(MessageId.Create()));
            Assert.True(TextMessage.TryCreate(MessageId.Create(), 33, writtenAt, "a", out var oneByteText));
            Assert.True(TextMessage.TryCreate(MessageId.Create(), 34, writtenAt, new string('a', 220), out var maxShortText));
            var oneByteFrame = alice.WriteFrame(oneByteText);
            var maxShortFrame = alice.WriteFrame(maxShortText);

            Assert.Equal(274, keepAliveFrame.Length);
            Assert.Equal(274, ackFrame.Length);
            Assert.Equal(274, oneByteFrame.Length);
            Assert.Equal(274, maxShortFrame.Length);
        }

        using var secondPeers = SessionPeers.CreateRandom();
        var (firstSession, firstResponder) = peers.ConnectConfirmed();
        var (secondSession, secondResponder) = secondPeers.ConnectConfirmed();
        using (firstSession)
        using (firstResponder)
        using (secondSession)
        using (secondResponder)
        {
            var frameA = firstSession.WriteFrame(KeepAlive.Instance);
            var frameB = secondSession.WriteFrame(KeepAlive.Instance);
            Assert.Equal(274, frameA.Length);
            Assert.Equal(274, frameB.Length);
            Assert.NotEqual(frameA, frameB);
        }
    }

    [Fact]
    public void GroupMessage_IdenticalPlaintexts_ProduceDistinctNoncesAndCiphertexts()
    {
        using var groupKey = GroupKey.Create();
        var groupId = GroupId.Create();
        using var author = KeySet.Create();
        Assert.True(GroupText.TryCreate(MessageId.Create(), 1, DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), "same group secret", out var text));

        var seenNonces = new HashSet<string>(StringComparer.Ordinal);
        var seenEnvelopes = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < 32; index++)
        {
            var sealedMessage = GroupMessage.Seal(groupKey, groupId, 1, author, text);
            var raw = sealedMessage.ToBytes();
            var nonceHex = Convert.ToHexStringLower(raw.AsSpan(GroupMessage.NonceOffset, GroupKey.NonceLength));
            Assert.True(seenNonces.Add(nonceHex));
            Assert.True(seenEnvelopes.Add(Convert.ToHexStringLower(raw)));
            Assert.True(sealedMessage.HasValidSignature());
            Assert.True(sealedMessage.TryOpen(groupKey, out var opened));
            Assert.Equal(text, opened);
        }

        Assert.Equal(32, seenNonces.Count);
        Assert.Equal(32, seenEnvelopes.Count);
    }

    [Fact]
    public void ConnectionHint_BruteForceRandomTags_AllRejectedSilently()
    {
        using var own = KeySet.Create();
        var contactKeys = new List<KeySet>(10);
        var contacts = new List<SessionContact>(10);
        try
        {
            for (var index = 0; index < 10; index++)
            {
                var peer = KeySet.Create();
                contactKeys.Add(peer);
                Assert.True(SessionContact.TryCreate(own, peer.IdentityKey, peer.StaticKey, out var contact));
                contacts.Add(contact);
            }

            Span<byte> randomHint = stackalloc byte[ConnectionHint.Length];
            for (var attempt = 0; attempt < 1_000; attempt++)
            {
                RandomNumberGenerator.Fill(randomHint);
                Assert.False(ConnectionHint.TryIdentify(randomHint, contacts, out var caller));
                Assert.Null(caller);
            }
        }
        finally
        {
            foreach (var contact in contacts)
            {
                contact.Dispose();
            }

            foreach (var keySet in contactKeys)
            {
                keySet.Dispose();
            }
        }
    }

    [Fact]
    public void Ed25519_CrossDomainSignatureReplay_IsRejected()
    {
        using var keys = KeySet.Create();
        Assert.True(DisplayName.TryCreate("Alice", out var name));
        var code = ContactCode.Create(keys, name);
        var raw = code.ToBytes();
        var body = raw[..^64];
        var signature = raw[^64..];

        Assert.True(keys.IdentityKey.Verify(WithPrefix("P2PM/contact-code/v1"u8, body), signature));
        Assert.False(keys.IdentityKey.Verify(body, signature));
        Assert.False(keys.IdentityKey.Verify(WithPrefix("P2PM/group-message/v1"u8, body), signature));
        Assert.False(keys.IdentityKey.Verify(WithPrefix("P2PM/group-record/v1"u8, body), signature));
        Assert.False(keys.IdentityKey.Verify(WithPrefix("P2PM/group-ack/v1"u8, body), signature));
    }

    private static byte[] WithPrefix(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> body)
    {
        var combined = new byte[prefix.Length + body.Length];
        prefix.CopyTo(combined);
        body.CopyTo(combined.AsSpan(prefix.Length));
        return combined;
    }
}
