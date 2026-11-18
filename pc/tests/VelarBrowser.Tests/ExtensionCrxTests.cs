using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using VelarBrowser.Services;
using Xunit;

namespace VelarBrowser.Tests;

public class ExtensionCrxTests
{
    [Fact]
    public void Crx3_signed_package_passes_verification()
    {
        var (crx, id) = BuildCrx3(ZipPayload());
        ExtensionService.VerifyCrxSignature(crx, id);
    }

    [Fact]
    public void Crx3_tampered_payload_is_rejected()
    {
        var (crx, id) = BuildCrx3(ZipPayload());
        crx[^5] ^= 0xFF;
        Assert.Throws<InvalidOperationException>(() => ExtensionService.VerifyCrxSignature(crx, id));
    }

    [Fact]
    public void Crx3_package_for_another_id_is_rejected()
    {
        var (crx, _) = BuildCrx3(ZipPayload());
        Assert.Throws<InvalidOperationException>(
            () => ExtensionService.VerifyCrxSignature(crx, new string('a', 32)));
    }

    [Fact]
    public void Crx2_signed_package_passes_and_tampering_is_rejected()
    {
        var (crx, id) = BuildCrx2(ZipPayload());
        ExtensionService.VerifyCrxSignature(crx, id);
        crx[^3] ^= 0xFF;
        Assert.Throws<InvalidOperationException>(() => ExtensionService.VerifyCrxSignature(crx, id));
    }

    private static byte[] ZipPayload()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("manifest.json");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("{\"manifest_version\":3,\"name\":\"Teste\",\"version\":\"1.0\"}");
        }
        return stream.ToArray();
    }

    private static (byte[] Crx, string Id) BuildCrx3(byte[] payload)
    {
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var id = ComputeId(key);
        var signedData = Field(1, SHA256.HashData(key).AsSpan(0, 16).ToArray());
        var preimage = Concat(
            Encoding.ASCII.GetBytes("CRX3 SignedData\0"),
            U32(signedData.Length),
            signedData,
            payload);
        var signature = rsa.SignData(preimage, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var proof = Concat(Field(1, key), Field(2, signature));
        var header = Concat(Field(2, proof), Field(10000, signedData));
        var crx = Concat(Encoding.ASCII.GetBytes("Cr24"), U32(3), U32(header.Length), header, payload);
        return (crx, id);
    }

    private static (byte[] Crx, string Id) BuildCrx2(byte[] payload)
    {
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var id = ComputeId(key);
        var signature = rsa.SignData(payload, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
        var crx = Concat(
            Encoding.ASCII.GetBytes("Cr24"),
            U32(2),
            U32(key.Length),
            U32(signature.Length),
            key,
            signature,
            payload);
        return (crx, id);
    }

    private static string ComputeId(byte[] publicKey)
    {
        var hash = SHA256.HashData(publicKey);
        var builder = new StringBuilder(32);
        for (var i = 0; i < 16; i++)
        {
            builder.Append((char)('a' + (hash[i] >> 4)));
            builder.Append((char)('a' + (hash[i] & 0xF)));
        }
        return builder.ToString();
    }

    private static byte[] Field(int number, byte[] payload) =>
        Concat(Varint((ulong)((number << 3) | 2)), Varint((ulong)payload.Length), payload);

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>(10);
        do
        {
            var current = (byte)(value & 0x7F);
            value >>= 7;
            if (value != 0) current |= 0x80;
            bytes.Add(current);
        } while (value != 0);
        return bytes.ToArray();
    }

    private static byte[] U32(int value) => BitConverter.GetBytes((uint)value);

    private static byte[] Concat(params byte[][] parts)
    {
        var size = parts.Sum(p => p.Length);
        var result = new byte[size];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }
        return result;
    }
}
