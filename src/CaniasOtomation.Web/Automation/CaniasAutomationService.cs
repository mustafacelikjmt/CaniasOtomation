using CaniasOtomation.Web.Contracts;
using Microsoft.Playwright;

namespace CaniasOtomation.Web.Automation;

public sealed class CaniasAutomationService(ILogger<CaniasAutomationService> logger)
{
    private static readonly SemaphoreSlim BrowserInstallLock = new(1, 1);
    private static bool _browserReady;

    public async Task ExecuteAsync(
        AutomationWork work,
        Action<int, string> report,
        CancellationToken cancellationToken)
    {
        await EnsureBrowserAsync(cancellationToken);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        });
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            Locale = "tr-TR",
            IgnoreHTTPSErrors = false
        });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(20_000);
        page.SetDefaultNavigationTimeout(45_000);

        try
        {
            report(0, "Canias giriş sayfası açılıyor");
            await page.GotoAsync(work.Credentials.BaseUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
            cancellationToken.ThrowIfCancellationRequested();

            await LoginAsync(page, work.Credentials, cancellationToken);
            report(0, "ANSACTT00 ekranı açılıyor");
            await OpenPlanScreenAsync(page, cancellationToken);
            await SelectPlanRowAsync(page, work.RowNumber, cancellationToken);

            for (var copy = 1; copy <= work.CopyCount; copy++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                report(copy - 1, $"{copy}/{work.CopyCount}: Aktivite kopyalama formu açılıyor");
                await CopyOnceAsync(page, work.WorkLocation, cancellationToken);
                report(copy, $"{copy}/{work.CopyCount}: Kopyalama tamamlandı");
            }
        }
        catch (CaniasAutomationException)
        {
            throw;
        }
        catch (PlaywrightException exception)
        {
            throw new CaniasAutomationException(
                "Canias arayüzünde beklenen alan bulunamadı veya işlem zaman aşımına uğradı.", exception);
        }
        finally
        {
            logger.LogInformation("Canias otomasyon tarayıcısı kapatıldı.");
        }
    }

    private static async Task LoginAsync(
        IPage page,
        CaniasCredentials credentials,
        CancellationToken cancellationToken)
    {
        await page.Locator(CaniasSelectors.Username).FillAsync(credentials.Username);
        await page.Locator(CaniasSelectors.Password).FillAsync(credentials.Password);
        cancellationToken.ThrowIfCancellationRequested();

        await page.GetByRole(AriaRole.Button, new() { Name = "Oturumu Başlat", Exact = true }).ClickAsync();
        await page.WaitForURLAsync("**/session", new PageWaitForURLOptions { Timeout = 45_000 });

        var existingSessionDialog = page.Locator(CaniasSelectors.CopyDialog).Filter(new LocatorFilterOptions
        {
            HasText = "Bu sunucuya zaten bağlısınız"
        });
        var existingSessionClose = existingSessionDialog.GetByRole(
            AriaRole.Button,
            new() { Name = "Close", Exact = true });
        if (await existingSessionClose.CountAsync() == 1 && await existingSessionClose.IsVisibleAsync())
            await existingSessionClose.ClickAsync();

        cancellationToken.ThrowIfCancellationRequested();
    }

    private static async Task OpenPlanScreenAsync(IPage page, CancellationToken cancellationToken)
    {
        var copyButton = page.Locator(CaniasSelectors.CopyButton);
        if (await copyButton.CountAsync() == 0)
        {
            var search = page.GetByRole(AriaRole.Textbox, new() { Name = "Ara", Exact = true });
            await search.FillAsync("ANSACTT00");
            await search.PressAsync("Enter");
        }

        await copyButton.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
            Timeout = 30_000
        });
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static async Task SelectPlanRowAsync(IPage page, int rowNumber, CancellationToken cancellationToken)
    {
        var row = page.Locator(CaniasSelectors.PlanRowCell(rowNumber - 1));
        if (await row.CountAsync() != 1)
            throw new CaniasAutomationException($"{rowNumber}. plan satırı bulunamadı.");

        await row.ClickAsync();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static async Task CopyOnceAsync(
        IPage page,
        WorkLocation workLocation,
        CancellationToken cancellationToken)
    {
        await page.Locator(CaniasSelectors.CopyButton).ClickAsync();

        var warningOk = page.GetByRole(AriaRole.Button, new() { Name = "Tamam", Exact = true });
        try
        {
            await warningOk.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 5_000
            });
            await warningOk.ClickAsync();
        }
        catch (TimeoutException)
        {
            // Bazı Canias kurulumlarında bu uyarı gösterilmiyor.
        }

        var workLocationSelect = page.Locator(CaniasSelectors.WorkLocation);
        await workLocationSelect.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
            Timeout = 15_000
        });
        await workLocationSelect.SelectOptionAsync(new SelectOptionValue
        {
            Label = workLocation == WorkLocation.Office ? "Ofiste" : "Uzaktan"
        });
        cancellationToken.ThrowIfCancellationRequested();

        var dialog = page.Locator(CaniasSelectors.CopyDialog)
            .Filter(new LocatorFilterOptions { Has = workLocationSelect });
        var approve = dialog.Locator(CaniasSelectors.DialogOkButton);
        if (await approve.CountAsync() != 1)
            throw new CaniasAutomationException("Aktivite Kopyala onay düğmesi bulunamadı.");

        await approve.ClickAsync();
        await workLocationSelect.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Hidden,
            Timeout = 30_000
        });

        var resultOk = page.GetByRole(AriaRole.Button, new() { Name = "Tamam", Exact = true });
        try
        {
            await resultOk.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 2_000
            });
            if (await resultOk.CountAsync() == 1)
                await resultOk.ClickAsync();
        }
        catch (TimeoutException)
        {
            // Başarılı kopyalamadan sonra her kurulum bilgi penceresi göstermiyor.
        }
    }

    private static async Task EnsureBrowserAsync(CancellationToken cancellationToken)
    {
        if (_browserReady) return;

        await BrowserInstallLock.WaitAsync(cancellationToken);
        try
        {
            if (_browserReady) return;

            var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
            if (exitCode != 0)
                throw new CaniasAutomationException("Chromium bileşeni kurulamadı. İnternet bağlantısını kontrol edin.");

            _browserReady = true;
        }
        finally
        {
            BrowserInstallLock.Release();
        }
    }
}

public sealed class CaniasAutomationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
