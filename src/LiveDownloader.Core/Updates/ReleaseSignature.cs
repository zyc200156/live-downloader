using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;

namespace LiveDownloader.Core.Updates;

internal static class ReleaseSignature
{
    // Key rotation requires review and a new application release. Never import a key from the update response.
    private const string Fingerprint = "AC0CBBE6848D6A873464AF4E57CF65933B5A7581";
    internal const int MaxSums = 128 * 1024;
    internal const int MaxSignature = 8192;
    private static readonly Lazy<PgpPublicKey> Key = new(ReadKey);

    private static PgpPublicKey ReadKey()
    {
        using var resource = typeof(ReleaseSignature).Assembly.GetManifestResourceStream("yt-dlp-public.asc")!;
        using var decoder = PgpUtilities.GetDecoderStream(resource);
        var ring = new PgpPublicKeyRing(decoder);
        var key = ring.GetPublicKey();
        if (Convert.ToHexString(key.GetFingerprint()) != Fingerprint || key.BitStrength < 4096)
            throw new CryptographicException();
        return key;
    }

    public static string Verify(byte[] sums, byte[] detached)
    {
        if (sums.Length is 0 or > MaxSums || detached.Length is < 32 or > MaxSignature)
            throw new UpdateFailure(UpdateError.Signature);
        try
        {
            // Accept one binary detached signature over the original bytes, without newline conversion.
            using var input = new MemoryStream(detached, writable: false);
            var packets = new PgpObjectFactory(input);
            if (packets.NextPgpObject() is not PgpSignatureList { Count: 1 } list || packets.NextPgpObject() != null)
                throw new CryptographicException();
            var signature = list[0];
            if (signature.KeyId != Key.Value.KeyId || signature.SignatureType != PgpSignature.BinaryDocument ||
                signature.HashAlgorithm is not (HashAlgorithmTag.Sha256 or HashAlgorithmTag.Sha384 or HashAlgorithmTag.Sha512))
                throw new CryptographicException();
            signature.InitVerify(Key.Value);
            signature.Update(sums);
            if (!signature.Verify()) throw new CryptographicException();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // OpenPGP parsers can throw different format and algorithm exceptions on malformed packets.
            throw new UpdateFailure(UpdateError.Signature);
        }
        return WindowsHash(sums);
    }

    internal static string WindowsHash(byte[] sums)
    {
        const string suffix = "  yt-dlp.exe";
        string? hash = null;
        using var lines = new StringReader(Encoding.ASCII.GetString(sums));
        while (lines.ReadLine() is { } line)
        {
            if (!line.EndsWith(suffix, StringComparison.Ordinal)) continue;
            if (hash != null || line.Length != 64 + suffix.Length || !line[..64].All(char.IsAsciiHexDigit))
                throw new UpdateFailure(UpdateError.Checksum);
            hash = line[..64].ToUpperInvariant();
        }
        return hash ?? throw new UpdateFailure(UpdateError.Checksum);
    }
}
