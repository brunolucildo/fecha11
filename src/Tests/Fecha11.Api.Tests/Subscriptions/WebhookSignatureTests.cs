using Fecha11.Modules.Subscriptions.Application;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Assinatura do webhook (spec 0039, R3): vários <c>v1</c> aceitos (rotação), <c>v0</c> ignorado, formato antigo preservado.</summary>
public sealed class WebhookSignatureTests
{
    private const string Secret = "whsec_test_secret";
    private const string Body = "{\"id\":\"evt_1\"}";
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static string Hex(string header) => header[(header.IndexOf("v1=", StringComparison.Ordinal) + 3)..];

    private static string WithUnix(DateTimeOffset when, params string[] parts) =>
        string.Join(",", new[] { $"t={when.ToUnixTimeSeconds()}" }.Concat(parts));

    [Fact]
    public void Two_v1_where_only_the_second_is_valid_verifies()
    {
        var valid = WebhookSignature.Sign(Secret, Now, Body);
        var header = WithUnix(Now, "v1=deadbeef", $"v1={Hex(valid)}");

        Assert.True(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Two_v1_both_invalid_does_not_verify()
    {
        var header = WithUnix(Now, "v1=deadbeef", "v1=cafebabe");

        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void v0_present_with_valid_v1_verifies()
    {
        var valid = WebhookSignature.Sign(Secret, Now, Body);
        var header = WithUnix(Now, "v0=abcdef", $"v1={Hex(valid)}");

        Assert.True(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Only_v0_does_not_verify_even_if_it_would_match()
    {
        var valid = WebhookSignature.Sign(Secret, Now, Body);
        var header = WithUnix(Now, $"v0={Hex(valid)}");

        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Legacy_single_v1_format_still_verifies()
    {
        var header = WebhookSignature.Sign(Secret, Now, Body);

        Assert.True(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Timestamp_older_than_tolerance_does_not_verify()
    {
        var header = WebhookSignature.Sign(Secret, Now.AddMinutes(-6), Body);

        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Timestamp_in_the_future_beyond_tolerance_does_not_verify()
    {
        var header = WebhookSignature.Sign(Secret, Now.AddMinutes(6), Body);

        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Timestamp_within_tolerance_verifies()
    {
        var header = WebhookSignature.Sign(Secret, Now.AddMinutes(-4), Body);

        Assert.True(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Fact]
    public void Empty_secret_does_not_verify()
    {
        var header = WebhookSignature.Sign(string.Empty, Now, Body);

        Assert.False(WebhookSignature.Verify(string.Empty, header, Body, Now));
    }

    [Theory]
    [InlineData("t=99999999999999,v1=00")]
    [InlineData("t=9223372036854775807,v1=00")]
    [InlineData("t=-99999999999999,v1=00")]
    [InlineData("t=253402300800,v1=00")]
    [InlineData("t=-62135596801,v1=00")]
    public void Timestamp_outside_the_unix_range_does_not_verify_and_does_not_throw(string header)
    {
        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_header_does_not_verify(string? header)
    {
        Assert.False(WebhookSignature.Verify(Secret, header, Body, Now));
    }
}
