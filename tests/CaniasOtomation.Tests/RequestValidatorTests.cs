using CaniasOtomation.Web.Automation;
using CaniasOtomation.Web.Contracts;

namespace CaniasOtomation.Tests;

public sealed class RequestValidatorTests
{
    [Fact]
    public void Validate_AcceptsExpectedRequest()
    {
        var request = new StartAutomationRequest(
            "http://example.test/CaniasWebClient/",
            "user",
            "password",
            true,
            WorkLocation.Office,
            3,
            1);

        Assert.Empty(RequestValidator.Validate(request));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("not-a-url")]
    [InlineData("ftp://example.test")]
    [InlineData("http://user:password@example.test/")]
    public void Validate_RejectsUnsafeUrls(string url)
    {
        var request = new StartAutomationRequest(
            url, "user", "password", true, WorkLocation.Remote, 1, 1);

        var errors = RequestValidator.Validate(request);

        Assert.Contains("baseUrl", errors.Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void Validate_RejectsOutOfRangeCopyCount(int count)
    {
        var request = new StartAutomationRequest(
            "https://example.test/", "user", null, false, WorkLocation.Office, count, 1);

        Assert.Contains("copyCount", RequestValidator.Validate(request).Keys);
    }

    [Fact]
    public void Normalize_AppendsTrailingSlash()
    {
        Assert.Equal("https://example.test/client/", CaniasUrl.Normalize("https://example.test/client"));
    }

    [Fact]
    public void PlanRowCell_UsesZeroBasedCaniasRow()
    {
        Assert.Equal("div[id*='OPRLIST--2-_1']", CaniasSelectors.PlanRowCell(2));
    }
}
