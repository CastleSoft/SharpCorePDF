using System.Formats.Asn1;
using System.Text;
using SharpCorePDF.Application.Services;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Exceptions;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Tests;

/// <summary>
/// Tests of the two things the signer has to settle before a signature is in the file: room for a value
/// whose size is only known once it is made, and a field name nothing else in the document has.
/// </summary>
public sealed class PdfSignatureWritingTests
{
    /// <summary>
    /// A value that outgrows the space reserved for it is given more and signed again, whether it would have
    /// run over the objects after the gap or past the end of the document.
    /// </summary>
    /// <param name="size">The size of the filler in the timestamp token, in bytes.</param>
    [Theory]
    [InlineData(7_900)]
    [InlineData(12_000)]
    [InlineData(40_000)]
    public async Task Makes_room_for_a_timestamp_token_larger_than_the_reserved_space(int size)
    {
        var provider = new SizedTimestampProvider(size, growth: 0);
        var signed = await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            SigningFixtures.Options(SigningFixtures.Certificate) with { TimestampProvider = provider });

        var validation = Assert.Single(await SigningFixtures.ValidateAsync(signed));

        Assert.Equal(PdfSignatureIntegrity.Valid, validation.Integrity);
        Assert.True(validation.Signer.HasTimestamp);
        Assert.True(validation.Signer.CoversWholeDocument);
        Assert.Equal(2, provider.Requests);
    }

    /// <summary>A value exactly as large as the reserved space is written into it, without a second attempt.</summary>
    [Fact]
    public async Task Writes_a_value_that_fills_the_reserved_space_exactly()
    {
        var certificate = SigningFixtures.Certificate;
        var options = SigningFixtures.Options(certificate);
        var probe = await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            options with { TimestampProvider = new SizedTimestampProvider(7_000, growth: 0) });

        // The space is what the signer reserves: eight kilobytes and the certificate.
        var (used, reserved) = Gap(probe);
        Assert.Equal(8192 + certificate.RawData.Length, reserved);

        var provider = new SizedTimestampProvider(7_000 + reserved - used, growth: 0);
        var signed = await SigningFixtures.SignAsync(SigningFixtures.BuildDocument(), options with { TimestampProvider = provider });

        Assert.Equal((reserved, reserved), Gap(signed));
        Assert.Equal(1, provider.Requests);
        Assert.Equal(PdfSignatureIntegrity.Valid, Assert.Single(await SigningFixtures.ValidateAsync(signed)).Integrity);
    }

    /// <summary>A value that outgrows the second reservation as well is refused, and nothing is written.</summary>
    [Fact]
    public async Task Refuses_a_token_that_keeps_growing()
    {
        using var content = new MemoryStream(SigningFixtures.BuildDocument(), writable: false);
        using var destination = new MemoryStream();
        var options = SigningFixtures.Options(SigningFixtures.Certificate) with
        {
            TimestampProvider = new SizedTimestampProvider(12_000, growth: 12_000),
        };

        await Assert.ThrowsAsync<PdfUnsupportedFeatureException>(() => new PdfDocumentSigner().SignAsync(
            "source.pdf", content, destination, options, password: null, TestContext.Current.CancellationToken));

        Assert.Equal(0L, destination.Length);
    }

    /// <summary>A second signature needs a name of its own; the same name is refused before anything is written.</summary>
    [Fact]
    public async Task Refuses_the_name_of_a_signature_the_document_already_has()
    {
        var once = await SigningFixtures.SignAsync(
            SigningFixtures.BuildDocument(),
            SigningFixtures.Options(SigningFixtures.Certificate, "Approval"));

        await RefusesNameAsync(once, "Approval");

        var twice = await SigningFixtures.SignAsync(once, SigningFixtures.Options(SigningFixtures.Certificate, "Approval2"));

        Assert.Equal(["Approval", "Approval2"], (await SigningFixtures.ValidateAsync(twice)).Select(item => item.Signer.FieldName));
    }

    /// <summary>
    /// The name of any other field is refused as well: a field, a field inside a group by its full name, and
    /// the group itself.
    /// </summary>
    /// <param name="name">The name to sign with.</param>
    [Theory]
    [InlineData("client")]
    [InlineData("person")]
    [InlineData("person.name")]
    public async Task Refuses_the_name_of_another_form_field(string name) => await RefusesNameAsync(await FormAsync(), name);

    /// <summary>A name that only resembles one in the form is free.</summary>
    /// <param name="name">The name to sign with.</param>
    [Theory]
    [InlineData("name")]
    [InlineData("Client")]
    [InlineData("person.signature")]
    [InlineData("personal")]
    public async Task Accepts_a_name_no_field_has(string name)
    {
        var signed = await SigningFixtures.SignAsync(await FormAsync(), SigningFixtures.Options(SigningFixtures.Certificate, name));

        Assert.Equal(name, Assert.Single(await SigningFixtures.ValidateAsync(signed)).Signer.FieldName);
    }

    /// <summary>Measures the signature value of a document and the space it was given, in bytes.</summary>
    private static (int Used, int Reserved) Gap(byte[] document)
    {
        var start = document.AsSpan().IndexOf("/Contents <"u8) + "/Contents <".Length;
        var length = document.AsSpan(start).IndexOf((byte)'>');
        var gap = Convert.FromHexString(Encoding.ASCII.GetString(document, start, length));

        return (new AsnReader(gap, AsnEncodingRules.DER).PeekEncodedValue().Length, gap.Length);
    }

    private static async Task RefusesNameAsync(byte[] document, string name)
    {
        using var content = new MemoryStream(document, writable: false);
        using var destination = new MemoryStream();

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => new PdfDocumentSigner().SignAsync(
            "source.pdf",
            content,
            destination,
            SigningFixtures.Options(SigningFixtures.Certificate, name),
            password: null,
            TestContext.Current.CancellationToken));

        Assert.Contains($"'{name}'", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0L, destination.Length);
    }

    private static Task<byte[]> FormAsync() =>
        new PdfDocumentEditorService(new PdfDocumentReader(), new PdfEditEngine()).ApplyToArrayAsync(
            new PdfByteArraySource(SigningFixtures.BuildDocument(), "form.pdf"),
            PdfEditPlan.Create().SetForm(PdfForm.Create(
                PdfFormFields.Text(1, "client", new PdfRectangle(20, 20, 100, 40)),
                PdfFormFields.Text(1, "person.name", new PdfRectangle(20, 60, 100, 80)))),
            password: null,
            TestContext.Current.CancellationToken);

    /// <summary>Answers with something shaped like a token, with filler where the certificates would be.</summary>
    private sealed class SizedTimestampProvider(int size, int growth) : IPdfTimestampProvider
    {
        public int Requests { get; private set; }

        public Task<ReadOnlyMemory<byte>> GetTimestampTokenAsync(
            ReadOnlyMemory<byte> digest,
            PdfHashAlgorithm hashAlgorithm,
            CancellationToken cancellationToken = default)
        {
            var writer = new AsnWriter(AsnEncodingRules.DER);

            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.2.840.113549.1.7.2");

                using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
                using (writer.PushSequence())
                {
                    writer.WriteInteger(3);
                    writer.WriteOctetString(new byte[size + (Requests * growth)]);
                }
            }

            Requests++;

            return Task.FromResult<ReadOnlyMemory<byte>>(writer.Encode());
        }
    }
}
