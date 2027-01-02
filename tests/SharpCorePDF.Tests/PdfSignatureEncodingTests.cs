using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using SharpCorePDF.Domain.ValueObjects;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the encoding of a signature value against the standards other readers hold it to.
/// </summary>
/// <remarks>
/// The writer and the validator of this library share their idea of the encoding, so a round trip through
/// both proves nothing about it. These tests take the CMS out of the file and read it with the platform's
/// own ASN.1 reader and keys instead.
/// </remarks>
public sealed class PdfSignatureEncodingTests
{
    private const string SigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string EcdsaWithSha256 = "1.2.840.10045.4.3.2";
    private const string EcdsaWithSha384 = "1.2.840.10045.4.3.3";
    private const string EcdsaWithSha512 = "1.2.840.10045.4.3.4";
    private const string Sha256WithRsa = "1.2.840.113549.1.1.11";

    /// <summary>
    /// An elliptic-curve signature value is the DER sequence of its two numbers (RFC 3279), and its algorithm
    /// identifier states no parameters (RFC 5758). The validator accepts a value in that form.
    /// </summary>
    /// <param name="algorithm">The digest to sign with.</param>
    /// <param name="expectedAlgorithm">The signature algorithm the CMS must name.</param>
    [Theory]
    [InlineData(PdfHashAlgorithm.Sha256, EcdsaWithSha256)]
    [InlineData(PdfHashAlgorithm.Sha384, EcdsaWithSha384)]
    [InlineData(PdfHashAlgorithm.Sha512, EcdsaWithSha512)]
    public async Task Writes_an_elliptic_curve_signature_the_way_cms_defines_it(PdfHashAlgorithm algorithm, string expectedAlgorithm)
    {
        var certificate = SigningFixtures.EcCertificate;
        var signed = await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            SigningFixtures.Options(certificate) with { HashAlgorithm = algorithm });

        var signer = ReadSigner(signed);
        using var key = certificate.GetECDsaPublicKey();

        Assert.True(key!.VerifyData(signer.SignedAttributes, signer.Signature, Name(algorithm), DSASignatureFormat.Rfc3279DerSequence));
        Assert.Equal(expectedAlgorithm, signer.Algorithm);
        Assert.False(signer.HasParameters);

        var validation = Assert.Single(await SigningFixtures.ValidateAsync(signed));

        Assert.Equal(PdfSignatureIntegrity.Valid, validation.Integrity);
        Assert.Empty(validation.Problems);
    }

    /// <summary>An RSA signature keeps the null parameters its algorithm identifier requires (RFC 4055).</summary>
    [Fact]
    public async Task Keeps_the_null_parameters_of_an_rsa_signature()
    {
        var certificate = SigningFixtures.Certificate;
        var signer = ReadSigner(await SigningFixtures.SignAsync(SigningFixtures.BuildDocument(), SigningFixtures.Options(certificate)));
        using var key = certificate.GetRSAPublicKey();

        Assert.True(key!.VerifyData(signer.SignedAttributes, signer.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        Assert.Equal(Sha256WithRsa, signer.Algorithm);
        Assert.True(signer.HasParameters);
    }

    /// <summary>
    /// An elliptic-curve value that is not the DER sequence is a signature that does not verify, and is
    /// answered as one rather than with an exception.
    /// </summary>
    [Fact]
    public async Task Reports_an_elliptic_curve_value_that_is_not_a_der_sequence_as_invalid()
    {
        var signed = await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            SigningFixtures.Options(SigningFixtures.EcCertificate));

        var value = Encoding.ASCII.GetBytes(Convert.ToHexString(ReadSigner(signed).Signature));
        var start = signed.AsSpan().IndexOf(value);

        Assert.True(start > 0);
        signed.AsSpan(start, value.Length).Fill((byte)'F');

        var validation = Assert.Single(await SigningFixtures.ValidateAsync(signed));

        Assert.Equal(PdfSignatureIntegrity.Invalid, validation.Integrity);
        Assert.Contains(validation.Problems, problem => problem.Kind == PdfSignatureProblemKind.SignatureMismatch);
    }

    /// <summary>
    /// The CAdES attribute holds a sequence of certificate identifiers, each a sequence of its own (RFC 5035),
    /// and the one it holds names the certificate that signed. SHA-256 is the default and is not stated.
    /// </summary>
    /// <param name="algorithm">The digest to sign with.</param>
    /// <param name="expectedDigest">The digest identifier the attribute states, or null for the default.</param>
    [Theory]
    [InlineData(PdfHashAlgorithm.Sha256, null)]
    [InlineData(PdfHashAlgorithm.Sha384, "2.16.840.1.101.3.4.2.2")]
    [InlineData(PdfHashAlgorithm.Sha512, "2.16.840.1.101.3.4.2.3")]
    public async Task Writes_the_cades_attribute_as_a_sequence_of_certificate_identifiers(PdfHashAlgorithm algorithm, string? expectedDigest)
    {
        var certificate = SigningFixtures.Certificate;
        var signer = ReadSigner(await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            SigningFixtures.Options(certificate) with { HashAlgorithm = algorithm, UseCades = true }));

        var attribute = new AsnReader(ReadAttribute(signer.SignedAttributes, SigningCertificateV2), AsnEncodingRules.DER).ReadSequence();
        var identifiers = attribute.ReadSequence();
        var identifier = identifiers.ReadSequence();

        Assert.False(identifiers.HasData);
        Assert.False(attribute.HasData);

        if (expectedDigest is not null)
        {
            Assert.Equal(expectedDigest, identifier.ReadSequence().ReadObjectIdentifier());
        }

        Assert.Equal(CryptographicOperations.HashData(Name(algorithm), certificate.RawData), identifier.ReadOctetString());

        var issuerSerial = identifier.ReadSequence();
        var issuer = issuerSerial.ReadSequence().ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 4));

        Assert.Equal(certificate.IssuerName.RawData, issuer.ReadEncodedValue().ToArray());
        Assert.Equal(new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true), issuerSerial.ReadInteger());
        Assert.False(identifier.HasData);
    }

    private static HashAlgorithmName Name(PdfHashAlgorithm algorithm) => algorithm switch
    {
        PdfHashAlgorithm.Sha256 => HashAlgorithmName.SHA256,
        PdfHashAlgorithm.Sha384 => HashAlgorithmName.SHA384,
        _ => HashAlgorithmName.SHA512,
    };

    /// <summary>Reads the only signer of the only signature of a document.</summary>
    private static Signer ReadSigner(byte[] document)
    {
        var start = document.AsSpan().IndexOf("/Contents <"u8) + "/Contents <".Length;
        var length = document.AsSpan(start).IndexOf((byte)'>');
        var padded = Convert.FromHexString(Encoding.ASCII.GetString(document, start, length));

        // The value is followed by the unused part of its placeholder, which belongs to no structure.
        var signedData = new AsnReader(new AsnReader(padded, AsnEncodingRules.DER).ReadEncodedValue(), AsnEncodingRules.DER).ReadSequence();
        signedData.ReadObjectIdentifier();
        signedData = signedData.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();

        // Version, digest algorithms, encapsulated content and certificates come before the signers.
        for (var index = 0; index < 4; index++)
        {
            signedData.ReadEncodedValue();
        }

        var signer = signedData.ReadSetOf().ReadSequence();

        // Version, the name of the signer and the digest algorithm come before the signed attributes.
        for (var index = 0; index < 3; index++)
        {
            signer.ReadEncodedValue();
        }

        // What is signed carries the tag of a set, not the implicit tag it has inside the signer.
        var signedAttributes = signer.ReadEncodedValue().ToArray();
        signedAttributes[0] = 0x31;

        var algorithm = signer.ReadSequence();
        var identifier = algorithm.ReadObjectIdentifier();

        return new Signer(signedAttributes, identifier, algorithm.HasData, signer.ReadOctetString());
    }

    /// <summary>Reads the only value of a signed attribute.</summary>
    private static ReadOnlyMemory<byte> ReadAttribute(byte[] signedAttributes, string identifier)
    {
        var attributes = new AsnReader(signedAttributes, AsnEncodingRules.BER).ReadSetOf();

        while (attributes.HasData)
        {
            var attribute = attributes.ReadSequence();

            if (attribute.ReadObjectIdentifier() == identifier)
            {
                return attribute.ReadSetOf().ReadEncodedValue();
            }
        }

        throw new InvalidOperationException($"The signature has no signed attribute '{identifier}'.");
    }

    private sealed record Signer(byte[] SignedAttributes, string Algorithm, bool HasParameters, byte[] Signature);
}
