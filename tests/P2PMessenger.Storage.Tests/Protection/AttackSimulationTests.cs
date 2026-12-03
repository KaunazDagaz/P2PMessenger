using System.Security.Cryptography;
using System.Text;
using P2PMessenger.Storage.Protection;

namespace P2PMessenger.Storage.Tests.Protection;

public sealed class AttackSimulationTests
{
    [Fact]
    public void RecordKeys_IdenticalPlaintexts_ProduceDistinctNoncesAndCiphertexts()
    {
        var dataKey = RandomNumberGenerator.GetBytes(RecordKeys.DataKeyLength);
        using var keys = RecordKeys.Derive(dataKey);
        var location = new RecordLocation("message", "text_enc", 42);
        var plaintext = Encoding.UTF8.GetBytes("identical stored secret");

        var seenNonces = new HashSet<string>(StringComparer.Ordinal);
        var seenCiphertexts = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < 64; index++)
        {
            var sealedValue = keys.Seal(location, plaintext);
            Assert.True(seenNonces.Add(Convert.ToHexStringLower(sealedValue.AsSpan(0, RecordKeys.NonceLength))));
            Assert.True(seenCiphertexts.Add(Convert.ToHexStringLower(sealedValue)));
            Assert.True(keys.TryOpen(location, sealedValue, out var opened));
            Assert.Equal(plaintext, opened);
        }

        Assert.Equal(64, seenNonces.Count);
        Assert.Equal(64, seenCiphertexts.Count);
    }

    [Fact]
    public void PassphraseKeyWrap_Format1OfflineBruteForce_RejectsAllWrongGuesses()
    {
        var dataKey = RandomNumberGenerator.GetBytes(RecordKeys.DataKeyLength);
        const string CorrectPassphrase = "correct horse battery";
        var wrapped = PassphraseKeyWrap.Wrap(dataKey, CorrectPassphrase, PassphraseKdf.Default);
        string[] wrongGuesses =
        [
            "wrong guess 01",
            "correct horse batterx",
            "Correct Horse Battery",
        ];

        var buffer = new byte[RecordKeys.DataKeyLength];
        foreach (var guess in wrongGuesses)
        {
            Assert.Equal(PassphraseUnwrapOutcome.WrongPassphrase, PassphraseKeyWrap.TryUnwrap(wrapped, guess, buffer));
        }

        Assert.Equal(PassphraseUnwrapOutcome.Succeeded, PassphraseKeyWrap.TryUnwrap(wrapped, CorrectPassphrase, buffer));
        Assert.Equal(dataKey, buffer);
    }

    [Fact]
    public void PassphraseKeyWrap_Format2WithoutKeystoreShare_DefeatsOfflineBruteForceEvenWithCorrectPassphrase()
    {
        var dataKey = RandomNumberGenerator.GetBytes(RecordKeys.DataKeyLength);
        var genuineShare = RandomNumberGenerator.GetBytes(PassphraseKeyWrap.ShareLength);
        var protectedShare = RandomNumberGenerator.GetBytes(64);
        const string CorrectPassphrase = "correct horse battery";
        var wrapped = PassphraseKeyWrap.Wrap(
            dataKey,
            CorrectPassphrase,
            PassphraseKdf.Default,
            DataKeyProtection.WindowsDpapi,
            genuineShare,
            protectedShare);

        var buffer = new byte[RecordKeys.DataKeyLength];
        var wrongShare = new byte[PassphraseKeyWrap.ShareLength];
        for (var attempt = 0; attempt < 4; attempt++)
        {
            RandomNumberGenerator.Fill(wrongShare);
            Assert.Equal(PassphraseUnwrapOutcome.WrongPassphrase, PassphraseKeyWrap.TryUnwrap(wrapped, CorrectPassphrase, wrongShare, buffer));
        }

        Assert.Equal(PassphraseUnwrapOutcome.Succeeded, PassphraseKeyWrap.TryUnwrap(wrapped, CorrectPassphrase, genuineShare, buffer));
        Assert.Equal(dataKey, buffer);
    }
}
