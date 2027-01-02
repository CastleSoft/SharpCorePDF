using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using SharpCorePDF.Domain.Aggregates;
using SharpCorePDF.Domain.Ports;
using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Sources;

namespace SharpCorePDF.Validation;

/// <summary>The signed documents of the corpus, and the certificates the run makes to sign them.</summary>
internal static partial class CorpusWriter
{
    /// <summary>
    /// Signs a document once, twice, once followed by an appended edit, and once in each of the other forms
    /// the signer writes: with an elliptic-curve key, and as CAdES.
    /// </summary>
    private static async Task<object> WriteSignedAsync(string directory, IServiceProvider services, byte[] standard)
    {
        using var certificate = CreateCertificate();
        using var curve = CreateCurveCertificate(certificate);
        await File.WriteAllTextAsync(Path.Combine(directory, "signer.pem"), certificate.ExportCertificatePem()).ConfigureAwait(false);

        var signer = services.GetRequiredService<IPdfSigner>();
        var once = await SignAsync(signer, standard, certificate, "FirstSignature").ConfigureAwait(false);
        var twice = await SignAsync(signer, once, certificate, "SecondSignature").ConfigureAwait(false);
        var edited = await AppendAsync(services, once, PdfEditPlan.Create().RotatePage(1, PageRotation.Clockwise90)).ConfigureAwait(false);

        var elliptic = await SignAsync(signer, standard, curve, "CurveSignature").ConfigureAwait(false);
        var cades = await SignAsync(signer, standard, certificate, "CadesSignature", useCades: true).ConfigureAwait(false);

        await SaveAsync(directory, "signed.pdf", once).ConfigureAwait(false);
        await SaveAsync(directory, "signed-twice.pdf", twice).ConfigureAwait(false);
        await SaveAsync(directory, "signed-then-edited.pdf", edited).ConfigureAwait(false);
        await SaveAsync(directory, "signed-ecdsa.pdf", elliptic).ConfigureAwait(false);
        await SaveAsync(directory, "signed-cades.pdf", cades).ConfigureAwait(false);

        return new
        {
            anchor = "signer.pem",
            files = new object[]
            {
                new { file = "signed.pdf", signatures = new[] { new { field = "FirstSignature", coverage = "ENTIRE_FILE" } } },
                new
                {
                    file = "signed-twice.pdf",
                    signatures = new[]
                    {
                        new { field = "FirstSignature", coverage = "ENTIRE_REVISION" },
                        new { field = "SecondSignature", coverage = "ENTIRE_FILE" },
                    },
                },
                new { file = "signed-then-edited.pdf", signatures = new[] { new { field = "FirstSignature", coverage = "ENTIRE_REVISION" } } },
                new { file = "signed-ecdsa.pdf", signatures = new[] { new { field = "CurveSignature", coverage = "ENTIRE_FILE" } } },
                new { file = "signed-cades.pdf", signatures = new[] { new { field = "CadesSignature", coverage = "ENTIRE_FILE" } } },
            },
        };
    }

    private static async Task<byte[]> SignAsync(
        IPdfSigner signer,
        byte[] document,
        X509Certificate2 certificate,
        string field,
        bool useCades = false)
    {
        using var destination = new MemoryStream();

        await signer.SignAsync(
            new PdfByteArraySource(document, "source.pdf"),
            destination,
            new PdfSignatureOptions
            {
                Certificate = certificate,
                FieldName = field,
                Reason = "Validation corpus",
                SigningTime = Moment,
                UseCades = useCades,
            },
            password: null,
            CancellationToken.None).ConfigureAwait(false);

        return destination.ToArray();
    }

    /// <summary>A self-signed certificate that lives for the run, the shape the signing example uses.</summary>
    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest(
            "CN=SharpCorePDF Validation Signer, O=SharpCorePDF",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation | X509KeyUsageFlags.KeyCertSign, false));

        using var created = request.CreateSelfSigned(Moment.AddDays(-1), Moment.AddYears(10));

        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>An elliptic-curve certificate the run's signer issues, so one anchor covers every signed file.</summary>
    private static X509Certificate2 CreateCurveCertificate(X509Certificate2 issuer)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var issuerKey = issuer.GetRSAPrivateKey()!;
        var request = new CertificateRequest("CN=SharpCorePDF Validation Curve Signer, O=SharpCorePDF", key, HashAlgorithmName.SHA256);

        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, false));

        using var issued = request.Create(
            issuer.SubjectName,
            X509SignatureGenerator.CreateForRSA(issuerKey, RSASignaturePadding.Pkcs1),
            issuer.NotBefore,
            issuer.NotAfter,
            [0x01]);
        using var created = issued.CopyWithPrivateKey(key);

        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
    }
}
