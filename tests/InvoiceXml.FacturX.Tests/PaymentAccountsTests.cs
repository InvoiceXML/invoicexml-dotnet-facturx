using System.Text.Json;

namespace InvoiceXml.FacturX.Tests;

public class PaymentAccountsTests
{
#pragma warning disable CS0618 // The obsolete single-account properties are what these tests cover.
    [Fact]
    public void Obsolete_setters_create_the_first_account_when_the_list_is_empty()
    {
        var details = new PaymentDetails
        {
            PaymentAccountIdentifier = "FR7630006000011234567890189",
            PaymentAccountName = "Atelier Dupont SARL",
            Bic = "BNPAFRPPXXX",
        };

        var account = Assert.Single(details.PaymentAccounts);
        Assert.Equal("FR7630006000011234567890189", account.PaymentAccountIdentifier);
        Assert.Equal("Atelier Dupont SARL", account.PaymentAccountName);
        Assert.Equal("BNPAFRPPXXX", account.Bic);
        Assert.Equal("FR7630006000011234567890189", details.PaymentAccountIdentifier);
    }

    [Fact]
    public void Obsolete_setters_update_the_first_account_and_leave_the_others()
    {
        var details = new PaymentDetails
        {
            PaymentAccounts =
            {
                new PaymentAccount { PaymentAccountIdentifier = "FR7630006000011234567890189" },
                new PaymentAccount { PaymentAccountIdentifier = "FR7610107001011234567890129" },
            },
        };

        details.Bic = "BNPAFRPPXXX";
        details.PaymentAccountIdentifier = "FR7630004000031234567890143";

        Assert.Equal(2, details.PaymentAccounts.Count);
        Assert.Equal("FR7630004000031234567890143", details.PaymentAccounts[0].PaymentAccountIdentifier);
        Assert.Equal("BNPAFRPPXXX", details.PaymentAccounts[0].Bic);
        Assert.Equal("FR7610107001011234567890129", details.PaymentAccounts[1].PaymentAccountIdentifier);
        Assert.Null(details.PaymentAccounts[1].Bic);
    }

    [Fact]
    public void Clearing_an_obsolete_property_on_an_empty_list_adds_no_account()
    {
        var details = new PaymentDetails { Bic = null };

        Assert.Empty(details.PaymentAccounts);
        Assert.Null(details.Bic);
    }

    [Fact]
    public async Task Request_carries_payment_accounts_and_no_single_account_keys()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyFile(TestData.Pdf, "application/pdf", "invoice.pdf");
        var invoice = TestData.Invoice();
        invoice.PaymentDetails = new PaymentDetails
        {
            PaymentMeansCode = PaymentMeansCodes.SepaCreditTransfer,
            PaymentAccountIdentifier = "FR7630006000011234567890189",
            Bic = "BNPAFRPPXXX",
        };
        invoice.PaymentDetails.PaymentAccounts.Add(new PaymentAccount { PaymentAccountIdentifier = "FR7610107001011234567890129" });

        await client.CreateFacturXAsync(invoice);

        using var json = JsonDocument.Parse(handler.Requests[0].Body);
        var payment = json.RootElement.GetProperty("invoice").GetProperty("paymentDetails");
        var accounts = payment.GetProperty("paymentAccounts");
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.Equal("FR7630006000011234567890189", accounts[0].GetProperty("paymentAccountIdentifier").GetString());
        Assert.Equal("BNPAFRPPXXX", accounts[0].GetProperty("bic").GetString());
        Assert.Equal("FR7610107001011234567890129", accounts[1].GetProperty("paymentAccountIdentifier").GetString());
        Assert.False(payment.TryGetProperty("paymentAccountIdentifier", out _));
        Assert.False(payment.TryGetProperty("paymentAccountName", out _));
        Assert.False(payment.TryGetProperty("bic", out _));
    }

    [Fact]
    public async Task Response_payment_accounts_are_read_into_the_list()
    {
        var (client, handler) = TestData.CreateClient();
        handler.ReplyJson(
            """
            {
              "invoice": {
                "invoiceNumber": "F-2026-0042",
                "paymentDetails": {
                  "paymentMeansCode": "58",
                  "paymentAccounts": [
                    { "paymentAccountIdentifier": "FR7630006000011234567890189", "paymentAccountName": "Atelier Dupont SARL", "bic": "BNPAFRPPXXX" },
                    { "paymentAccountIdentifier": "FR7610107001011234567890129" }
                  ]
                }
              }
            }
            """);

        var invoice = await client.ExtractJsonAsync(TestData.Pdf);

        var details = Assert.IsType<PaymentDetails>(invoice.PaymentDetails);
        Assert.Equal(2, details.PaymentAccounts.Count);
        Assert.Equal("Atelier Dupont SARL", details.PaymentAccounts[0].PaymentAccountName);
        Assert.Equal("BNPAFRPPXXX", details.PaymentAccounts[0].Bic);
        Assert.Equal("FR7610107001011234567890129", details.PaymentAccounts[1].PaymentAccountIdentifier);
        Assert.Equal("FR7630006000011234567890189", details.PaymentAccountIdentifier);
    }
#pragma warning restore CS0618
}
