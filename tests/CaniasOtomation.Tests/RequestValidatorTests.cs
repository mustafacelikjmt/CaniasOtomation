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
    public void ScreenSelectors_ScopeToTransactionAndUseZeroBasedRow()
    {
        const string screen = "ANSACTT00_503";

        Assert.Equal("button[id^='ANSACTT00_503__'][id$='COPY']", CaniasSelectors.CopyButton(screen));
        Assert.Equal(
            "div[id^='ANSACTT00_503__'][id*='OPRLIST--2-_0']",
            CaniasSelectors.PlanRowHeader(screen, 2));
        Assert.Equal(
            "div[id^='ANSACTT00_503__'][id*='OPRLIST--2-_1']",
            CaniasSelectors.PlanRowFirstCell(screen, 2));
        Assert.Equal("input[id^='ANSACTT00_503__'][id$='SCWEEK']", CaniasSelectors.WeekNumber(screen));
        Assert.Equal("DOĞRU PROJE ADIMINI", CaniasSelectors.CopyWarningText);
        Assert.Equal("Eklendi, Listeyi yenileyiniz.", CaniasSelectors.CopySuccessText);
        Assert.Equal(".top-bar-usermenu .ant-dropdown-trigger", CaniasSelectors.UserMenuTrigger);
        Assert.Equal("Çıkmak istediğinize emin misiniz?", CaniasSelectors.LogoutConfirmationText);
    }

    [Fact]
    public void CleanDialogText_RemovesCaniasWindowChrome()
    {
        const string raw = "sentinelStart\nT BAS 2000 Error\nÇALIŞMA YERİNİ SEÇİNİZ.\nTamam\nsentinelEnd";

        Assert.Equal(
            "ÇALIŞMA YERİNİ SEÇİNİZ.",
            CaniasAutomationService.CleanDialogText(raw));
    }
}
