using System.Net;

namespace InvoiceXml.FacturX.Tests;

public class FileEndpointTests
{
    private const string InvalidResult =
        """
        {
          "valid": false,
          "detail": "Your invoice failed validation.",
          "data": {
            "hasEmbeddedXml": true,
            "schemaValid": true,
            "schematronValid": false,
            "conformanceLevel": "EN16931",
            "profile": "en16931",
            "customizationId": "urn:cen.eu:en16931:2017",
            "futureFlag": 42
          },
          "errors": [
            {
              "rule": "BR-CO-15",
              "layer": "en16931",
              "line": null,
              "message": "The total amount with VAT does not match.",
              "fields": ["totals.grandTotalAmount"],
              "raw": "Original validator output."
            }
          ],
          "warnings": [],
          "report": [
            {
              "name": "Invoice total amount with VAT",
              "section": "totals",
              "path": "totals.grandTotalAmount",
              "value": "1440.00",
              "isValid": false,
              "errors": [ { "rule": "BR-CO-15", "message": "The total amount with VAT does not match." } ],
              "warnings": []
            }
          ]
        }
        """;

    [Fact]
    public async Task ValidateFacturX_uploads_pdf_as_file_part_and_parses_the_verdict()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(InvalidResult);

        var result = await client.ValidateFacturXAsync(TestData.Pdf, "facture.pdf");

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/validate/facturx", request.Uri.AbsolutePath);
        var part = request.Part("file");
        Assert.Equal("facture.pdf", part.FileName);
        Assert.Equal("application/pdf", part.ContentType);
        Assert.Equal(TestData.Pdf, part.Body);
        Assert.DoesNotContain(request.Parts, p => p.Name == "rules");

        Assert.False(result.Valid);
        Assert.Equal("en16931", result.Data?.Profile);
        Assert.True(result.Data?.HasEmbeddedXml);
        Assert.False(result.Data?.SchematronValid);
        Assert.True(result.Data?.AdditionalData?.ContainsKey("futureFlag"));

        var error = Assert.Single(result.Errors);
        Assert.Equal("BR-CO-15", error.Rule);
        Assert.Equal(ValidationLayers.En16931, error.Layer);
        Assert.Equal(["totals.grandTotalAmount"], error.Fields);
        Assert.Empty(result.Warnings);

        var row = Assert.Single(result.Report!);
        Assert.Equal("totals.grandTotalAmount", row.Path);
        Assert.False(row.IsValid);
        Assert.Equal("BR-CO-15", Assert.Single(row.Errors).Rule);
    }

    [Fact]
    public async Task ValidateFacturX_reports_a_pdf_file_that_is_not_pdfa_3()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """
            {
              "valid": false,
              "detail": "The embedded XML is valid, but the PDF is not a valid PDF/A-3 document.",
              "data": { "hasEmbeddedXml": true, "pdfaValid": false, "schemaValid": true, "schematronValid": true, "profile": "en16931" },
              "errors": [
                {
                  "rule": "PDFA-6.3.2-2",
                  "layer": "pdfa",
                  "line": null,
                  "message": "If present, the F key's Print flag bit shall be set to 1.",
                  "fields": [],
                  "raw": "[PDFA-6.3.2-2] PDFA: ISO 19005-3:2012, clause 6.3.2, test 2, 1 failed check"
                }
              ],
              "warnings": []
            }
            """);

        var result = await client.ValidateFacturXAsync(TestData.Pdf, "facture.pdf");

        Assert.False(result.Valid);
        Assert.False(result.Data?.PdfaValid);
        Assert.True(result.Data?.SchematronValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("PDFA-6.3.2-2", error.Rule);
        Assert.Equal(ValidationLayers.Pdfa, error.Layer);
    }

    [Fact]
    public async Task ValidateFacturX_sends_each_rule_set_as_a_rules_field()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson("""{"valid":true,"errors":[],"warnings":[]}""");

        await client.ValidateFacturXAsync(TestData.Pdf, rules: [FacturXRuleSets.BrFr, " ", ""]);

        var rules = handler.Requests[0].Parts.Where(p => p.Name == "rules").ToList();
        Assert.Equal("br-fr", Assert.Single(rules).Text);
        Assert.Equal("invoice.pdf", handler.Requests[0].Part("file").FileName);
    }

    [Fact]
    public async Task Stream_overloads_buffer_non_seekable_streams()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson("""{"valid":true,"errors":[],"warnings":[]}""");

        using var stream = new NonSeekableStream(TestData.Pdf);
        await client.ValidateFacturXAsync(stream);

        Assert.Equal(TestData.Pdf, handler.Requests[0].Part("file").Body);
        Assert.Equal("invoice.pdf", handler.Requests[0].Part("file").FileName);
    }

    [Fact]
    public async Task EmbedFacturX_sends_pdf_xml_skip_validation_and_rules_parts()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyFile(TestData.Pdf, "application/pdf", "facture.pdf");

        var file = await client.EmbedFacturXAsync(TestData.Pdf, TestData.Xml, skipValidation: true, fileName: "facture.pdf", rules: [FacturXRuleSets.BrFr]);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/embed/facturx", request.Uri.AbsolutePath);
        Assert.Equal(TestData.Pdf, request.Part("pdf").Body);
        Assert.Equal("facture.pdf", request.Part("pdf").FileName);
        Assert.Equal(TestData.Xml, request.Part("xml").Body);
        Assert.Equal("factur-x.xml", request.Part("xml").FileName);
        Assert.Equal("application/xml", request.Part("xml").ContentType);
        Assert.Equal("true", request.Part("skipValidation").Text);
        Assert.Equal("br-fr", request.Part("rules").Text);
        Assert.Equal("facture.pdf", file.FileName);
    }

    [Fact]
    public async Task EmbedFacturX_omits_optional_fields_by_default()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyFile(TestData.Pdf, "application/pdf", "invoice.pdf");

        await client.EmbedFacturXAsync(TestData.Pdf, TestData.Xml);

        Assert.DoesNotContain(handler.Requests[0].Parts, p => p.Name is "skipValidation" or "rules");
    }

    [Fact]
    public async Task ExtractJson_returns_the_invoice_document()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """
            {
              "invoice": {
                "invoiceNumber": "F-2026-0042",
                "issueDate": "2026-06-14",
                "typeCode": "381",
                "currency": "EUR",
                "notes": ["Plain note", { "subjectCode": "PMT", "note": "Coded note" }],
                "seller": { "name": "Atelier Dupont SARL", "postalAddress": { "country": "FR" }, "legalRegistration": { "identifier": "123456789", "schemeId": "0002" } },
                "buyer": { "name": "Muster GmbH", "postalAddress": { "country": "DE" } },
                "totals": { "grandTotalAmount": 1440.00, "duePayableAmount": "1440.00" },
                "lines": [ { "quantity": 1, "unitCode": "C62", "priceDetails": { "netPrice": 1200 }, "vatInformation": { "categoryCode": "S", "rate": 20 }, "item": { "name": "Widget", "countryOfOrigin": "XX-UNKNOWN" } } ]
              }
            }
            """);

        var invoice = await client.ExtractJsonAsync(TestData.Pdf);

        Assert.Equal("/v1/extract/json", handler.Requests[0].Uri.AbsolutePath);
        Assert.Equal("application/pdf", handler.Requests[0].Part("file").ContentType);
        Assert.Equal("F-2026-0042", invoice.InvoiceNumber);
        Assert.Equal(new DateTime(2026, 6, 14), invoice.IssueDate);
        Assert.Equal(InvoiceTypeCode.CreditNote, invoice.TypeCode);
        Assert.Equal(CurrencyCode.EUR, invoice.Currency);
        Assert.Equal("Plain note", invoice.Notes[0].Note);
        Assert.Equal("PMT", invoice.Notes[1].SubjectCode);
        Assert.Equal(CountryCode.DE, invoice.Buyer?.PostalAddress?.Country);
        Assert.Equal("0002", invoice.Seller?.LegalRegistration?.SchemeId);
        Assert.Equal(1440.00m, invoice.Totals?.DuePayableAmount);
        Assert.Equal(VatCategoryCode.S, invoice.Lines[0].VatInformation?.CategoryCode);

        // A code this package version does not know yet reads as null instead of failing.
        Assert.Null(invoice.Lines[0].Item?.CountryOfOrigin);
    }

    [Fact]
    public async Task ParseJson_returns_the_invoice_confidence_and_language()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """
            {
              "invoice": { "invoiceNumber": "FA-2026-0815", "currency": "EUR", "lines": [ { "quantity": 2, "priceDetails": { "netPrice": 50 } } ] },
              "confidence": { "overall": 0.91, "areas": { "sellerIdentification": 0.98, "buyerIdentification": 0.95, "taxCalculation": 0.9, "lineItems": null } },
              "language": "fr"
            }
            """);

        var parsed = await client.ParseJsonAsync(TestData.Pdf, "scan.pdf");

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/parse/json", request.Uri.AbsolutePath);
        Assert.Equal(TestData.Pdf, request.Part("file").Body);
        Assert.Equal("scan.pdf", request.Part("file").FileName);
        Assert.Equal("FA-2026-0815", parsed.Invoice.InvoiceNumber);
        Assert.Equal(2m, parsed.Invoice.Lines[0].Quantity);
        Assert.Equal(0.91m, parsed.Confidence?.Overall);
        Assert.Equal(0.98m, parsed.Confidence?.Areas.SellerIdentification);
        Assert.Null(parsed.Confidence?.Areas.LineItems);
        Assert.Equal("fr", parsed.Language);
    }

    [Fact]
    public async Task ParseJson_without_confidence_or_language_returns_nulls()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson("""{ "invoice": { "invoiceNumber": "FA-2026-0816" } }""");

        using var stream = new MemoryStream(TestData.Pdf);
        var parsed = await client.ParseJsonAsync(stream);

        Assert.Equal(TestData.Pdf, Assert.Single(handler.Requests).Part("file").Body);
        Assert.Equal("FA-2026-0816", parsed.Invoice.InvoiceNumber);
        Assert.Null(parsed.Confidence);
        Assert.Null(parsed.Language);
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.ParseJsonAsync((byte[])null!));
    }

    [Fact]
    public async Task ParseJson_does_not_retry_too_many_requests()
    {
        var (client, handler) = TestData.CreateClient();
        var delays = new List<TimeSpan>();
        client.Transport.Delay = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
        handler.ReplyTooManyRequests(TimeSpan.FromSeconds(7));

        var ex = await Assert.ThrowsAsync<InvoiceXmlRateLimitException>(() => client.ParseJsonAsync(TestData.Pdf));

        Assert.Equal("/v1/parse/json", Assert.Single(handler.Requests).Uri.AbsolutePath);
        Assert.Empty(delays);
        Assert.Equal(TimeSpan.FromSeconds(7), ex.RetryAfter);
    }

    [Fact]
    public async Task ExtractJson_without_embedded_xml_throws_with_error_code()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """{"title":"No embedded XML","status":400,"detail":"The PDF does not contain an embedded invoice XML.","errorCode":4006}""",
            HttpStatusCode.BadRequest);

        var ex = await Assert.ThrowsAsync<InvoiceXmlApiException>(() => client.ExtractJsonAsync(TestData.Pdf));

        Assert.Equal((int)InvoiceXmlErrorCode.NoEmbeddedXml, ex.ErrorCode);
        Assert.False(ex.IsValidationError);
        Assert.Equal("The PDF does not contain an embedded invoice XML.", ex.Detail);
    }

    [Fact]
    public async Task ExtractAttachments_returns_the_zip_archive()
    {
        var (client, handler) = TestData.CreateClient();
        byte[] zip = [0x50, 0x4B, 0x03, 0x04];
        handler.ReplyFile(zip, "application/zip", "invoice-attachments.zip");

        var file = await client.ExtractAttachmentsAsync(TestData.Pdf, "facture.pdf");

        Assert.Equal("/v1/extract/attachments", handler.Requests[0].Uri.AbsolutePath);
        Assert.Equal("facture.pdf", handler.Requests[0].Part("file").FileName);
        Assert.Equal("application/zip", file.ContentType);
        Assert.Equal("invoice-attachments.zip", file.FileName);
        Assert.Equal(zip, file.ToArray());
    }

    [Fact]
    public async Task ExtractMeta_returns_what_the_file_is()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """
            {
              "type": "hybrid-pdf",
              "isEInvoice": true,
              "syntax": "cii",
              "profile": "en16931",
              "customizationId": "urn:cen.eu:en16931:2017",
              "validateWith": "/v1/validate/zugferd",
              "hasAttachments": true,
              "futureFlag": 42
            }
            """);

        var meta = await client.ExtractMetaAsync(TestData.Pdf, "piece-jointe.pdf");

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v1/extract/meta", request.Uri.AbsolutePath);
        Assert.Equal(TestData.Pdf, request.Part("file").Body);
        Assert.Equal("piece-jointe.pdf", request.Part("file").FileName);
        Assert.Equal("hybrid-pdf", meta.Type);
        Assert.True(meta.IsEInvoice);
        Assert.Equal("cii", meta.Syntax);
        Assert.Equal("en16931", meta.Profile);
        Assert.Equal("urn:cen.eu:en16931:2017", meta.CustomizationId);
        Assert.Equal("/v1/validate/zugferd", meta.ValidateWith);
        Assert.True(meta.HasAttachments);
    }

    [Fact]
    public async Task ExtractMeta_for_a_file_that_is_no_e_invoice_returns_nulls()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """{"type":"other","isEInvoice":false,"syntax":null,"profile":null,"customizationId":null,"validateWith":null,"hasAttachments":false}""");

        using var stream = new MemoryStream(TestData.Xml);
        var meta = await client.ExtractMetaAsync(stream);

        Assert.Equal(TestData.Xml, Assert.Single(handler.Requests).Part("file").Body);
        Assert.Equal("other", meta.Type);
        Assert.False(meta.IsEInvoice);
        Assert.Null(meta.Syntax);
        Assert.Null(meta.Profile);
        Assert.Null(meta.CustomizationId);
        Assert.Null(meta.ValidateWith);
        Assert.False(meta.HasAttachments);
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.ExtractMetaAsync((byte[])null!));
    }

    [Fact]
    public async Task ExtractMeta_retries_too_many_requests()
    {
        var (client, handler) = TestData.CreateClient();
        var delays = new List<TimeSpan>();
        client.Transport.Delay = (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };
        handler.ReplyTooManyRequests(TimeSpan.FromSeconds(2));
        handler.ReplyJson("""{"type":"pdf","isEInvoice":false,"hasAttachments":false}""");

        var meta = await client.ExtractMetaAsync(TestData.Pdf);

        Assert.Equal([TimeSpan.FromSeconds(2)], delays);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(TestData.Pdf, handler.Requests[1].Part("file").Body);
        Assert.Equal("pdf", meta.Type);
    }

    private sealed class NonSeekableStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;

        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }
}
