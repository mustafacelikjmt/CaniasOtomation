using CaniasOtomation.Web.Automation;
using CaniasOtomation.Web.Contracts;
using Microsoft.Playwright;

namespace CaniasOtomation.Tests;

public sealed class CaniasAutomationBrowserTests : IAsyncLifetime
{
    private const string ScreenPrefix = "ANSACTT00_1";
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async ValueTask InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();

        try
        {
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true
            });
        }
        catch (PlaywrightException exception) when (
            exception.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
            Assert.Equal(0, exitCode);
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = true
            });
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.CloseAsync();
        _playwright.Dispose();
    }

    [Fact]
    public async Task SelectOptionWithoutClick_IsResetByCaniasModel()
    {
        var page = await CreateFixturePageAsync("success");
        await OpenCopyFormAsync(page);
        var select = page.Locator(CaniasSelectors.WorkLocation(ScreenPrefix));

        await select.SelectOptionAsync(new SelectOptionValue { Label = "Ofiste" });
        await Task.Delay(1_700);

        Assert.Equal("Seçiniz", (await select.Locator("option:checked").InnerTextAsync()).Trim());
    }

    [Theory]
    [InlineData(WorkLocation.Office, "Ofiste")]
    [InlineData(WorkLocation.Remote, "Uzaktan")]
    public async Task SelectWorkLocation_ClicksAndKeepsSelectionStable(
        WorkLocation workLocation,
        string expectedLabel)
    {
        var page = await CreateFixturePageAsync("success");
        await OpenCopyFormAsync(page);
        var select = page.Locator(CaniasSelectors.WorkLocation(ScreenPrefix));

        await CaniasAutomationService.SelectWorkLocationAsync(
            page,
            select,
            workLocation,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(250));
        await Task.Delay(150);

        Assert.Equal(expectedLabel, (await select.Locator("option:checked").InnerTextAsync()).Trim());
    }

    [Fact]
    public async Task CopyOnce_RetriesWorkLocationValidationExactlyOnce()
    {
        var page = await CreateFixturePageAsync("workLocationRetry");

        await CaniasAutomationService.CopyOnceAsync(
            page,
            ScreenPrefix,
            WorkLocation.Office,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(100));

        Assert.Equal(2, await FixtureNumberAsync(page, "approveCount"));
        Assert.Equal(1, await FixtureNumberAsync(page, "successCount"));
    }

    [Fact]
    public async Task CopyOnce_DoesNotRetryUnknownErrorAndCleansMessage()
    {
        var page = await CreateFixturePageAsync("unknownError");

        var exception = await Assert.ThrowsAsync<CaniasAutomationException>(() =>
            CaniasAutomationService.CopyOnceAsync(
                page,
                ScreenPrefix,
                WorkLocation.Office,
                CancellationToken.None,
                TimeSpan.FromMilliseconds(100)));

        Assert.Equal("Canias kopyalama işlemini reddetti: Beklenmeyen hata oluştu.", exception.Message);
        Assert.Equal(1, await FixtureNumberAsync(page, "approveCount"));
        Assert.DoesNotContain("sentinel", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CopyOnce_CompletesTwiceWhenSuccessOverlaysCopyForm()
    {
        var page = await CreateFixturePageAsync("success");

        await CaniasAutomationService.CopyOnceAsync(
            page,
            ScreenPrefix,
            WorkLocation.Office,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(100));
        await CaniasAutomationService.CopyOnceAsync(
            page,
            ScreenPrefix,
            WorkLocation.Remote,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(100));

        Assert.Equal(2, await FixtureNumberAsync(page, "approveCount"));
        Assert.Equal(2, await FixtureNumberAsync(page, "successCount"));
        Assert.False(await page.Locator("#copyDialog").IsVisibleAsync());
        Assert.False(await page.Locator("#resultDialog").IsVisibleAsync());
    }

    [Theory]
    [InlineData("delayedWarning")]
    [InlineData("noWarning")]
    public async Task CopyOnce_HandlesDelayedOrMissingWarning(string mode)
    {
        var page = await CreateFixturePageAsync(mode);

        await CaniasAutomationService.CopyOnceAsync(
            page,
            ScreenPrefix,
            WorkLocation.Office,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(100));

        Assert.Equal(1, await FixtureNumberAsync(page, "approveCount"));
        Assert.Equal(1, await FixtureNumberAsync(page, "successCount"));
    }

    [Fact]
    public async Task LoadPreviousWeek_WaitsForCaniasModelBeforeSearching()
    {
        var page = await CreateFixturePageAsync("success");

        await CaniasAutomationService.LoadPreviousWeekAsync(
            page,
            ScreenPrefix,
            CancellationToken.None);

        Assert.Equal(
            "2026-28",
            (await page.Locator(CaniasSelectors.PlanRowFirstCell(ScreenPrefix, 0)).InnerTextAsync()).Trim());
        Assert.Equal(1, await FixtureNumberAsync(page, "searchCount"));
    }

    [Fact]
    public async Task LogoutAsync_ConfirmsExitAndWaitsForLoginForm()
    {
        var page = await CreateFixturePageAsync("success");

        await CaniasAutomationService.LogoutAsync(page, TimeSpan.FromSeconds(1));

        Assert.True(await page.Locator(CaniasSelectors.Username).IsVisibleAsync());
        Assert.Equal(1, await FixtureNumberAsync(page, "logoutCount"));
        Assert.Equal(0, await FixtureNumberAsync(page, "logoutCancelCount"));
    }

    [Fact]
    public async Task LogoutAsync_WhenLoginFormIsAlreadyVisible_DoesNotOpenUserMenu()
    {
        var page = await CreateFixturePageAsync("success");
        await page.EvaluateAsync(
            """
            () => {
              document.querySelector('#sessionShell').hidden = true;
              document.querySelector('#username').hidden = false;
            }
            """);

        await CaniasAutomationService.LogoutAsync(page, TimeSpan.FromSeconds(1));

        Assert.Equal(0, await FixtureNumberAsync(page, "userMenuOpenCount"));
        Assert.Equal(0, await FixtureNumberAsync(page, "logoutCount"));
    }

    [Fact]
    public async Task LogoutAsync_WhenLoginFormDoesNotReturn_ReportsFailure()
    {
        var page = await CreateFixturePageAsync("logoutStalls");

        var exception = await Assert.ThrowsAsync<CaniasAutomationException>(() =>
            CaniasAutomationService.LogoutAsync(page, TimeSpan.FromMilliseconds(100)));

        Assert.Equal(
            "Canias çıkış işlemi tamamlanamadı veya giriş ekranına dönüş doğrulanamadı.",
            exception.Message);
        Assert.Equal(1, await FixtureNumberAsync(page, "logoutCount"));
    }

    private async Task<IPage> CreateFixturePageAsync(string mode)
    {
        var page = await _browser.NewPageAsync();
        await page.SetContentAsync(FixtureHtml.Replace("__MODE__", mode, StringComparison.Ordinal));
        return page;
    }

    private static async Task OpenCopyFormAsync(IPage page)
    {
        await page.Locator(CaniasSelectors.CopyButton(ScreenPrefix)).ClickAsync();
        await page.GetByRole(
            AriaRole.Button,
            new() { Name = "Tamam", Exact = true }).ClickAsync();
        await page.Locator(CaniasSelectors.WorkLocation(ScreenPrefix)).WaitForAsync(
            new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
    }

    private static Task<int> FixtureNumberAsync(IPage page, string property) =>
        page.EvaluateAsync<int>($"() => window.fixture.{property}");

    private const string FixtureHtml = """
        <!doctype html>
        <html lang="tr">
        <body>
          <input id="username" hidden>
          <section id="sessionShell">
            <div class="top-bar-usermenu">
              <button class="ant-dropdown-trigger">Kullanıcı</button>
            </div>
            <ul id="userMenu" hidden>
              <li id="logoutMenuItem" role="menuitem">Çıkış</li>
            </ul>
          </section>

          <div id="logoutConfirm" role="dialog" hidden>
            <div>sentinelStart</div>
            <div>Çıkmak istediğinize emin misiniz?</div>
            <button id="logout-cancel">Cancel</button>
            <button id="logout-ok">OK</button>
            <div>sentinelEnd</div>
          </div>

          <button id="ANSACTT00_1__BASIC_COPY">Plan Kopyala</button>
          <input id="ANSACTT00_1__BASIC_SCWEEK" value="29">
          <button id="ANSACTT00_1__BASIC_BTNCALCWEEKPRE">Önceki Hafta</button>
          <button id="ANSACTT00_1__BASIC_SEARCH">Ara</button>
          <div id="ANSACTT00_1__BASIC_OPRLIST--0-_1"></div>

          <div id="warningDialog" role="dialog" hidden>
            <div>DOĞRU PROJE ADIMINI KOPYALADIĞINIZDAN EMİN OLUNUZ.</div>
            <button id="warning-ok">Tamam</button>
          </div>

          <div id="copyDialog" role="dialog" hidden>
            <label for="ANSACTT00_1__BASIC_ANSTMPPRDOPR_ANSWORKTYPE">Çalışma Yeri</label>
            <select id="ANSACTT00_1__BASIC_ANSTMPPRDOPR_ANSWORKTYPE">
              <option value="0">Ofiste</option>
              <option value="1">Yerinde</option>
              <option value="2">Uzaktan</option>
              <option value="3">Belirsiz</option>
              <option value="4" selected>Seçiniz</option>
            </select>
            <button id="ANSACTT00_1__BASIC_OK">OK</button>
            <button id="ANSACTT00_1__BASIC_CANCEL">İptal</button>
          </div>

          <div id="resultDialog" role="dialog" hidden>
            <div>sentinelStart</div>
            <div>T BAS 2000 <span id="resultKind">Info</span></div>
            <div id="resultMessage"></div>
            <button id="result-ok">Tamam</button>
            <div>sentinelEnd</div>
          </div>

          <script>
            window.fixture = {
              mode: '__MODE__',
              approveCount: 0,
              successCount: 0,
              resultWasSuccess: false,
              modelReady: false,
              focusReady: false,
              lastChangeWhen: 0,
              modelResetTimer: 0,
              workLocationRequestCount: 0,
              modelWeek: '29',
              searchCount: 0,
              userMenuOpenCount: 0,
              logoutCount: 0,
              logoutCancelCount: 0
            };

            const username = document.querySelector('#username');
            const sessionShell = document.querySelector('#sessionShell');
            const userMenuTrigger = document.querySelector('.top-bar-usermenu .ant-dropdown-trigger');
            const userMenu = document.querySelector('#userMenu');
            const logoutMenuItem = document.querySelector('#logoutMenuItem');
            const logoutConfirm = document.querySelector('#logoutConfirm');
            const logoutCancel = document.querySelector('#logout-cancel');
            const logoutOk = document.querySelector('#logout-ok');
            const copy = document.querySelector("button[id$='COPY']");
            const weekNumber = document.querySelector("input[id$='SCWEEK']");
            const previousWeek = document.querySelector("button[id$='BTNCALCWEEKPRE']");
            const search = document.querySelector("button[id$='SEARCH']");
            const firstPlan = document.querySelector("div[id*='OPRLIST--0-_1']");
            const warning = document.querySelector('#warningDialog');
            const warningOk = document.querySelector('#warning-ok');
            const copyDialog = document.querySelector('#copyDialog');
            const workLocation = document.querySelector("select[id$='ANSTMPPRDOPR_ANSWORKTYPE']");
            const approve = document.querySelector("button[id$='OK']");
            const resultDialog = document.querySelector('#resultDialog');
            const resultKind = document.querySelector('#resultKind');
            const resultMessage = document.querySelector('#resultMessage');
            const resultOk = document.querySelector('#result-ok');

            userMenuTrigger.addEventListener('click', () => {
              window.fixture.userMenuOpenCount++;
              userMenu.hidden = false;
            });

            logoutMenuItem.addEventListener('click', () => {
              userMenu.hidden = true;
              logoutConfirm.hidden = false;
            });

            logoutCancel.addEventListener('click', () => {
              window.fixture.logoutCancelCount++;
              logoutConfirm.hidden = true;
            });

            logoutOk.addEventListener('click', () => {
              window.fixture.logoutCount++;
              logoutConfirm.hidden = true;
              if (window.fixture.mode === 'logoutStalls') {
                return;
              }
              sessionShell.hidden = true;
              username.hidden = false;
            });

            previousWeek.addEventListener('click', () => {
              weekNumber.value = '28';
              setTimeout(() => { window.fixture.modelWeek = '28'; }, 300);
            });

            search.addEventListener('click', () => {
              window.fixture.searchCount++;
              firstPlan.textContent = window.fixture.modelWeek === '28' ? '2026-28' : '';
            });

            copy.addEventListener('click', () => {
              if (window.fixture.mode === 'noWarning') {
                openCopyForm();
                return;
              }

              if (window.fixture.mode === 'delayedWarning') {
                setTimeout(() => { warning.hidden = false; }, 750);
                return;
              }

              warning.hidden = false;
            });

            warningOk.addEventListener('click', () => {
              warning.hidden = true;
              openCopyForm();
            });

            function openCopyForm() {
              copyDialog.hidden = false;
              workLocation.value = '4';
              window.fixture.modelReady = false;
              window.fixture.focusReady = false;
              window.fixture.lastChangeWhen = 0;
              clearTimeout(window.fixture.modelResetTimer);
            }

            workLocation.addEventListener('focus', () => {
              setTimeout(() => { window.fixture.focusReady = true; }, 500);
            });

            workLocation.addEventListener('change', () => {
              window.fixture.lastChangeWhen = Date.now();
              requestWorkLocationChange(workLocation.selectedIndex);
            });

            workLocation.addEventListener('click', () => {
              if (!window.fixture.lastChangeWhen ||
                  Date.now() - window.fixture.lastChangeWhen >= 1000) {
                requestWorkLocationChange(workLocation.selectedIndex);
              }
            });

            function requestWorkLocationChange(selectedIndex) {
              window.fixture.workLocationRequestCount++;

              if (window.fixture.focusReady && selectedIndex !== 4) {
                clearTimeout(window.fixture.modelResetTimer);
                window.fixture.modelReady = true;
                return;
              }

              window.fixture.modelReady = false;
              clearTimeout(window.fixture.modelResetTimer);
              window.fixture.modelResetTimer = setTimeout(() => {
                if (!window.fixture.modelReady) {
                  workLocation.value = '4';
                }
              }, 1500);
            }

            approve.addEventListener('click', () => {
              window.fixture.approveCount++;

              if (!window.fixture.modelReady) {
                workLocation.value = '4';
                showResult('Error', 'ÇALIŞMA YERİNİ SEÇİNİZ. (Ofis,Yerinden,Belirsiz)', false);
                return;
              }

              if (window.fixture.mode === 'workLocationRetry' && window.fixture.approveCount === 1) {
                workLocation.value = '4';
                window.fixture.modelReady = false;
                showResult('Error', 'ÇALIŞMA YERİNİ SEÇİNİZ. (Ofis,Yerinden,Belirsiz)', false);
                return;
              }

              if (window.fixture.mode === 'unknownError') {
                showResult('Error', 'Beklenmeyen hata oluştu.', false);
                return;
              }

              window.fixture.successCount++;
              showResult('Info', 'Eklendi, Listeyi yenileyiniz.', true);
            });

            resultOk.addEventListener('click', () => {
              resultDialog.hidden = true;
              if (window.fixture.resultWasSuccess) {
                copyDialog.hidden = true;
              }
            });

            function showResult(kind, message, success) {
              window.fixture.resultWasSuccess = success;
              resultKind.textContent = kind;
              resultMessage.textContent = message;
              resultDialog.hidden = false;
            }
          </script>
        </body>
        </html>
        """;
}
