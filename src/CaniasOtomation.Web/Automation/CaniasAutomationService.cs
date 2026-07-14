using CaniasOtomation.Web.Contracts;
using Microsoft.Playwright;
using System.Text.RegularExpressions;

namespace CaniasOtomation.Web.Automation;

public sealed class CaniasAutomationService(
    ILogger<CaniasAutomationService> logger,
    IConfiguration configuration)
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
            Headless = configuration.GetValue("Canias:Headless", true)
        });
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            Locale = "tr-TR",
            IgnoreHTTPSErrors = false
        });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(20_000);
        page.SetDefaultNavigationTimeout(45_000);
        var sessionStarted = false;
        Exception? operationFailure = null;
        var currentStage = "Canias giriş sayfasını açma";

        try
        {
            report(0, "Canias giriş sayfası açılıyor");
            await page.GotoAsync(work.Credentials.BaseUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });
            cancellationToken.ThrowIfCancellationRequested();

            currentStage = "Canias oturumu açma";
            await LoginAsync(page, work.Credentials, cancellationToken);
            sessionStarted = true;
            currentStage = "açık oturum uyarısını kapatma";
            await DismissExistingSessionWarningAsync(page, cancellationToken);
            report(0, "ANSACTT00 ekranı açılıyor");
            currentStage = "ANSACTT00 ekranını açma";
            var screenPrefix = await OpenPlanScreenAsync(page, cancellationToken);
            currentStage = $"{work.RowNumber}. plan satırını seçme";
            await SelectPlanRowAsync(page, screenPrefix, work.RowNumber, cancellationToken);

            for (var copy = 1; copy <= work.CopyCount; copy++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                report(copy - 1, $"{copy}/{work.CopyCount}: Aktivite kopyalama formu açılıyor");
                await CopyOnceAsync(
                    page,
                    screenPrefix,
                    work.WorkLocation,
                    cancellationToken,
                    reportStage: stage => currentStage = $"{copy}/{work.CopyCount}: {stage}");
                report(copy, $"{copy}/{work.CopyCount}: Kopyalama tamamlandı");
            }
        }
        catch (CaniasAutomationException exception)
        {
            operationFailure = exception;
            throw;
        }
        catch (PlaywrightException exception)
        {
            var wrappedException = new CaniasAutomationException(
                $"Canias'ta \"{currentStage}\" adımındaki ekran öğesi bulunamadı veya zaman aşımına uğradı.",
                exception);
            logger.LogWarning(exception, "Canias otomasyonu {Stage} adımında başarısız oldu.", currentStage);
            operationFailure = wrappedException;
            throw wrappedException;
        }
        catch (TimeoutException exception)
        {
            var wrappedException = new CaniasAutomationException(
                $"Canias'ta \"{currentStage}\" adımı zaman aşımına uğradı.",
                exception);
            logger.LogWarning(exception, "Canias otomasyonu {Stage} adımında zaman aşımına uğradı.", currentStage);
            operationFailure = wrappedException;
            throw wrappedException;
        }
        catch (Exception exception)
        {
            operationFailure = exception;
            throw;
        }
        finally
        {
            if (sessionStarted)
            {
                try
                {
                    if (operationFailure is null)
                        report(work.CopyCount, "Canias oturumu kapatılıyor");

                    await LogoutAsync(page);
                    logger.LogInformation("Otomasyonun açtığı Canias oturumu kapatıldı.");
                }
                catch (Exception logoutException) when (operationFailure is not null)
                {
                    logger.LogWarning(
                        logoutException,
                        "Başarısız otomasyon işinden sonra Canias oturumu kapatılamadı.");
                }
                catch (Exception logoutException)
                {
                    throw new CaniasAutomationException(
                        "Plan kopyalama tamamlandı ancak Canias oturumu kapatılamadı. " +
                        "Aynı planı yeniden kopyalamayın; Canias oturumunu manuel kapatın.",
                        logoutException);
                }
            }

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
    }

    private static async Task DismissExistingSessionWarningAsync(
        IPage page,
        CancellationToken cancellationToken)
    {
        var existingSessionDialog = page.Locator(CaniasSelectors.CopyDialog).Filter(new LocatorFilterOptions
        {
            HasText = "Bu sunucuya zaten bağlısınız"
        }).First;
        var existingSessionClose = existingSessionDialog.GetByRole(
            AriaRole.Button,
            new() { Name = "Close", Exact = true }).First;

        var hasExistingSessionDialog = false;
        try
        {
            await existingSessionClose.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 5_000
            });
            hasExistingSessionDialog = true;
        }
        catch (TimeoutException)
        {
            // Başka açık Canias oturumu yoksa bu pencere gösterilmez.
        }

        if (hasExistingSessionDialog)
        {
            await existingSessionClose.ClickAsync();
            await existingSessionDialog.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Hidden,
                Timeout = 10_000
            });
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static async Task LogoutAsync(IPage page, TimeSpan? completionTimeout = null)
    {
        if (page.IsClosed)
            throw new CaniasAutomationException("Canias sayfası kapandığı için oturum kapatma doğrulanamadı.");

        var loginForm = page.Locator(CaniasSelectors.Username);
        if (await loginForm.CountAsync() == 1 && await loginForm.IsVisibleAsync())
            return;

        try
        {
            var userMenu = page.Locator(CaniasSelectors.UserMenuTrigger);
            await userMenu.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 10_000
            });
            await userMenu.ClickAsync();

            var logout = page.GetByRole(
                AriaRole.Menuitem,
                new() { Name = "Çıkış", Exact = true }).Last;
            await logout.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 5_000
            });
            await logout.ClickAsync();

            var confirmation = page.Locator(CaniasSelectors.CopyDialog)
                .Filter(new LocatorFilterOptions { HasText = CaniasSelectors.LogoutConfirmationText })
                .Last;
            await confirmation.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 5_000
            });

            var confirm = confirmation.GetByRole(
                AriaRole.Button,
                new() { Name = "OK", Exact = true });
            if (await confirm.CountAsync() != 1)
                throw new CaniasAutomationException("Canias çıkış onayı bulunamadı.");

            await confirm.ClickAsync();
            await loginForm.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = (float)(completionTimeout ?? TimeSpan.FromSeconds(30)).TotalMilliseconds
            });
        }
        catch (CaniasAutomationException)
        {
            throw;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            throw new CaniasAutomationException(
                "Canias çıkış işlemi tamamlanamadı veya giriş ekranına dönüş doğrulanamadı.",
                exception);
        }
    }

    private static async Task<string> OpenPlanScreenAsync(IPage page, CancellationToken cancellationToken)
    {
        var copyButtons = page.Locator(CaniasSelectors.CopyButtonCandidates);
        try
        {
            // ANSACTT00 bazı kullanıcılar için girişte otomatik açılıyor.
            await copyButtons.First.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 15_000
            });
        }
        catch (TimeoutException)
        {
            var search = page.GetByRole(AriaRole.Textbox, new() { Name = "Ara", Exact = true });
            await search.FillAsync("ANSACTT00");
            await search.PressAsync("Enter");

            await copyButtons.First.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 30_000
            });
        }
        cancellationToken.ThrowIfCancellationRequested();
        return await GetNewestScreenPrefixAsync(copyButtons);
    }

    private static async Task<string> GetNewestScreenPrefixAsync(ILocator copyButtons)
    {
        var candidates = await copyButtons.AllAsync();
        var prefixes = new List<(string Prefix, int Sequence)>();

        foreach (var candidate in candidates)
        {
            var id = await candidate.GetAttributeAsync("id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var doubleSeparator = id.IndexOf("__", StringComparison.Ordinal);
            var singleSeparator = id.IndexOf('_');
            if (singleSeparator < 0 || doubleSeparator <= singleSeparator ||
                !int.TryParse(id[(singleSeparator + 1)..doubleSeparator], out var sequence))
            {
                continue;
            }

            prefixes.Add((id[..doubleSeparator], sequence));
        }

        if (prefixes.Count == 0)
            throw new CaniasAutomationException("Aktif ANSACTT00 ekranı belirlenemedi.");

        return prefixes.MaxBy(item => item.Sequence).Prefix;
    }

    private static async Task SelectPlanRowAsync(
        IPage page,
        string screenPrefix,
        int rowNumber,
        CancellationToken cancellationToken)
    {
        var firstRowHeader = page.Locator(CaniasSelectors.PlanRowHeader(screenPrefix, 0));
        await WaitForVisibleRowAsync(firstRowHeader, 1, cancellationToken);

        var firstRowData = page.Locator(CaniasSelectors.PlanRowFirstCell(screenPrefix, 0));
        await firstRowData.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Visible,
            Timeout = 30_000
        });

        if (!await WaitForNonEmptyTextAsync(firstRowData, 1_500, cancellationToken))
            await LoadPreviousWeekAsync(page, screenPrefix, cancellationToken);

        var rowHeader = page.Locator(CaniasSelectors.PlanRowHeader(screenPrefix, rowNumber - 1));
        await WaitForVisibleRowAsync(rowHeader, rowNumber, cancellationToken);

        var rowData = page.Locator(CaniasSelectors.PlanRowFirstCell(screenPrefix, rowNumber - 1));
        if (!await WaitForNonEmptyTextAsync(rowData, 30_000, cancellationToken))
        {
            throw new CaniasAutomationException(
                $"{rowNumber}. satırda kopyalanabilecek kayıtlı bir plan bulunamadı.");
        }

        if (await rowHeader.CountAsync() != 1)
            throw new CaniasAutomationException($"{rowNumber}. plan satırı benzersiz olarak bulunamadı.");

        await rowHeader.ClickAsync();
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static async Task LoadPreviousWeekAsync(
        IPage page,
        string screenPrefix,
        CancellationToken cancellationToken)
    {
        var previousWeek = page.Locator(CaniasSelectors.PreviousWeekButton(screenPrefix));
        var search = page.Locator(CaniasSelectors.SearchButton(screenPrefix));
        var weekNumber = page.Locator(CaniasSelectors.WeekNumber(screenPrefix));

        if (await previousWeek.CountAsync() != 1 ||
            await search.CountAsync() != 1 ||
            await weekNumber.CountAsync() != 1)
        {
            throw new CaniasAutomationException("Önceki hafta planları açılamadı.");
        }

        var currentWeek = await weekNumber.InputValueAsync();
        await previousWeek.ClickAsync();
        await WaitForWeekChangeAsync(weekNumber, currentWeek, cancellationToken);
        await search.ClickAsync();

        var firstSavedPlan = page.Locator(CaniasSelectors.PlanRowFirstCell(screenPrefix, 0));
        if (!await WaitForNonEmptyTextAsync(firstSavedPlan, 30_000, cancellationToken))
        {
            throw new CaniasAutomationException(
                "Geçerli veya önceki haftada kopyalanabilecek kayıtlı bir plan bulunamadı.");
        }
    }

    private static async Task WaitForWeekChangeAsync(
        ILocator weekNumber,
        string currentWeek,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var selectedWeek = await weekNumber.InputValueAsync();
            if (!string.Equals(selectedWeek, currentWeek, StringComparison.Ordinal))
            {
                // Görünen değer önce değişiyor; Canias modeli yaklaşık yarım saniye sonra hazır.
                await Task.Delay(600, cancellationToken);
                return;
            }

            await Task.Delay(100, cancellationToken);
        }

        throw new CaniasAutomationException("Önceki hafta seçimi Canias formuna uygulanamadı.");
    }

    private static async Task WaitForVisibleRowAsync(
        ILocator row,
        int rowNumber,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await row.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 30_000
            });
        }
        catch (TimeoutException exception)
        {
            throw new CaniasAutomationException(
                $"{rowNumber}. plan satırı 30 saniye içinde yüklenmedi.",
                exception);
        }
    }

    private static async Task<bool> WaitForNonEmptyTextAsync(
        ILocator locator,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await locator.CountAsync() == 1 &&
                await locator.IsVisibleAsync() &&
                !string.IsNullOrWhiteSpace(await locator.InnerTextAsync()))
            {
                return true;
            }

            await Task.Delay(200, cancellationToken);
        }

        return false;
    }

    internal static async Task CopyOnceAsync(
        IPage page,
        string screenPrefix,
        WorkLocation workLocation,
        CancellationToken cancellationToken,
        TimeSpan? selectionStabilityDuration = null,
        Action<string>? reportStage = null)
    {
        reportStage?.Invoke("Plan Kopyala düğmesine basma");
        await page.Locator(CaniasSelectors.CopyButton(screenPrefix)).ClickAsync();

        var workLocationSelect = page.Locator(CaniasSelectors.WorkLocation(screenPrefix));
        reportStage?.Invoke("Aktivite Kopyala formunu açma");
        await WaitForCopyFormAsync(page, workLocationSelect, cancellationToken, reportStage);

        var dialog = page.Locator(CaniasSelectors.CopyDialog)
            .Filter(new LocatorFilterOptions { Has = workLocationSelect });
        var approve = dialog.Locator(CaniasSelectors.DialogOkButton);
        if (await approve.CountAsync() != 1)
            throw new CaniasAutomationException("Aktivite Kopyala onay düğmesi bulunamadı.");

        for (var approvalAttempt = 0; approvalAttempt <= 1; approvalAttempt++)
        {
            reportStage?.Invoke("çalışma yerini seçme ve doğrulama");
            await SelectWorkLocationAsync(
                page,
                workLocationSelect,
                workLocation,
                cancellationToken,
                selectionStabilityDuration);

            reportStage?.Invoke("Aktivite Kopyala işlemini onaylama");
            await approve.ClickAsync();
            reportStage?.Invoke("Canias kopyalama sonucunu bekleme");
            var result = await WaitForCopyResultAsync(page, workLocationSelect, cancellationToken);
            if (result.Kind == CopyResultKind.Success)
                return;

            if (result.Kind == CopyResultKind.WorkLocationRequired && approvalAttempt == 0)
            {
                await workLocationSelect.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 10_000
                });
                continue;
            }

            throw new CaniasAutomationException(
                result.Message ?? "Canias kopyalama işlemini reddetti.");
        }
    }

    internal static async Task SelectWorkLocationAsync(
        IPage page,
        ILocator workLocationSelect,
        WorkLocation workLocation,
        CancellationToken cancellationToken,
        TimeSpan? stabilityDuration = null)
    {
        var expectedWorkLocation = workLocation == WorkLocation.Office ? "Ofiste" : "Uzaktan";
        var requiredStability = stabilityDuration ?? TimeSpan.FromSeconds(3);

        for (var selectionAttempt = 0; selectionAttempt < 2; selectionAttempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Canias önce CONTROLGAINFOCUS, sonra CONTROLCLICK Troia olayını bekliyor.
            // Gerçek tıklama odağı sunucu modeline taşır; seçimden bir saniye sonraki
            // ikinci tıklama da React bileşeninin seçili indeksi tekrar göndermesini sağlar.
            await workLocationSelect.ClickAsync();
            await page.Keyboard.PressAsync("Escape");
            await Task.Delay(250, cancellationToken);
            await workLocationSelect.SelectOptionAsync(
                new SelectOptionValue { Label = expectedWorkLocation });

            if (!await IsSelectionStableAsync(
                    workLocationSelect,
                    expectedWorkLocation,
                    TimeSpan.FromMilliseconds(1_100),
                    cancellationToken))
            {
                continue;
            }

            await workLocationSelect.ClickAsync();
            await page.Keyboard.PressAsync("Escape");

            if (await IsSelectionStableAsync(
                    workLocationSelect,
                    expectedWorkLocation,
                    requiredStability,
                    cancellationToken))
            {
                return;
            }
        }

        throw new CaniasAutomationException(
            $"{expectedWorkLocation} çalışma yeri Canias formuna kalıcı olarak uygulanamadı; işlem onaylanmadı.");
    }

    private static async Task<bool> IsSelectionStableAsync(
        ILocator workLocationSelect,
        string expectedWorkLocation,
        TimeSpan stabilityDuration,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.Add(stabilityDuration);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await workLocationSelect.CountAsync() != 1 ||
                !await workLocationSelect.IsVisibleAsync())
            {
                return false;
            }

            var selectedOption = workLocationSelect.Locator("option:checked");
            if (await selectedOption.CountAsync() != 1 ||
                !string.Equals(
                    (await selectedOption.InnerTextAsync()).Trim(),
                    expectedWorkLocation,
                    StringComparison.Ordinal))
            {
                return false;
            }

            if (DateTime.UtcNow >= deadline)
                return true;

            await Task.Delay(200, cancellationToken);
        }
    }

    private static async Task<CopyResult> WaitForCopyResultAsync(
        IPage page,
        ILocator workLocationSelect,
        CancellationToken cancellationToken)
    {
        var dialogs = page.Locator(CaniasSelectors.CopyDialog);
        var deadline = DateTime.UtcNow.AddSeconds(30);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (var index = await dialogs.CountAsync() - 1; index >= 0; index--)
            {
                var resultDialog = dialogs.Nth(index);
                if (!await resultDialog.IsVisibleAsync())
                    continue;

                var dismiss = resultDialog.GetByRole(
                    AriaRole.Button,
                    new() { Name = "Tamam", Exact = true });
                if (await dismiss.CountAsync() != 1)
                    continue;

                var resultText = await resultDialog.InnerTextAsync();
                var succeeded = resultText.Contains(
                    CaniasSelectors.CopySuccessText,
                    StringComparison.OrdinalIgnoreCase);
                var workLocationRequired = resultText.Contains(
                    CaniasSelectors.WorkLocationRequiredText,
                    StringComparison.OrdinalIgnoreCase);

                await dismiss.ClickAsync();

                if (succeeded)
                {
                    await CloseCompletedCopyFormAsync(resultDialog, workLocationSelect);
                    return new CopyResult(CopyResultKind.Success);
                }

                await WaitForDialogToCloseAsync(resultDialog);
                var summary = CleanDialogText(resultText);

                if (workLocationRequired)
                {
                    return new CopyResult(
                        CopyResultKind.WorkLocationRequired,
                        "Çalışma yeri Canias formuna uygulanamadı; işlem onaylanmadı.");
                }

                return new CopyResult(
                    CopyResultKind.Error,
                    string.IsNullOrWhiteSpace(summary)
                        ? "Canias kopyalama işlemini reddetti."
                        : $"Canias kopyalama işlemini reddetti: {summary}");
            }

            await Task.Delay(200, cancellationToken);
        }

        throw new CaniasAutomationException(
            "Canias, kopyalama onayından sonra 30 saniye içinde sonuç döndürmedi.");
    }

    private static async Task WaitForDialogToCloseAsync(ILocator resultDialog)
    {
        try
        {
            await resultDialog.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Hidden,
                Timeout = 10_000
            });
        }
        catch (TimeoutException)
        {
            // Sonuç okunmuştur; Canias'ın pencere animasyonunun gecikmesi asıl hatayı değiştirmez.
        }
    }

    internal static string CleanDialogText(string dialogText)
    {
        var cleaned = Regex.Replace(
            dialogText,
            @"\bsentinel(?:Start|End)\b",
            string.Empty,
            RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(
            cleaned,
            @"\bT\s+BAS\s+\d+\s+(?:Error|Info|Warning)\b",
            string.Empty,
            RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(
            cleaned,
            @"\bTamam\b",
            string.Empty,
            RegexOptions.IgnoreCase);

        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    private static async Task CloseCompletedCopyFormAsync(
        ILocator resultDialog,
        ILocator workLocationSelect)
    {
        try
        {
            await resultDialog.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Hidden,
                Timeout = 10_000
            });
            await workLocationSelect.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Hidden,
                Timeout = 10_000
            });
        }
        catch (TimeoutException)
        {
            // Kayıt başarıyla eklenmiştir; Canias'ın pencereyi geç kapatması sonucu değiştirmez.
        }
    }

    private static async Task WaitForCopyFormAsync(
        IPage page,
        ILocator workLocationSelect,
        CancellationToken cancellationToken,
        Action<string>? reportStage)
    {
        var warningDialog = page.Locator(CaniasSelectors.CopyDialog).Filter(new LocatorFilterOptions
        {
            HasText = CaniasSelectors.CopyWarningText
        });
        var errorDialog = page.Locator(CaniasSelectors.CopyDialog).Filter(new LocatorFilterOptions
        {
            HasText = "Error ("
        });
        var deadline = DateTime.UtcNow.AddSeconds(15);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await workLocationSelect.CountAsync() == 1 && await workLocationSelect.IsVisibleAsync())
                return;

            if (await warningDialog.CountAsync() == 1 && await warningDialog.IsVisibleAsync())
            {
                reportStage?.Invoke("plan kopyalama uyarısını onaylama");
                var warningOk = warningDialog.GetByRole(
                    AriaRole.Button,
                    new() { Name = "Tamam", Exact = true });
                if (await warningOk.CountAsync() != 1)
                    throw new CaniasAutomationException("Plan kopyalama uyarısının onay düğmesi bulunamadı.");

                // Canias, uyarı ilk göründüğünde Ant Design düğmesini birkaç kez yeniden
                // render ediyor. Hemen tıklamak öğenin sürekli DOM'dan ayrılmasına yol açıyor.
                await Task.Delay(750, cancellationToken);
                if (!await warningDialog.IsVisibleAsync())
                    continue;

                try
                {
                    await warningOk.ClickAsync(new LocatorClickOptions { Timeout = 5_000 });
                }
                catch (TimeoutException)
                {
                    if (!await warningDialog.IsVisibleAsync())
                        continue;

                    // Bu yalnızca kayıt oluşturmayan bilgilendirme penceresini onaylar.
                    // Ant düğmesi kararlılık kontrolü sırasında yeniden çizilirse React
                    // click olayını mevcut düğmeye doğrudan göndererek güvenli biçimde geç.
                    await warningOk.DispatchEventAsync("click");
                }

                continue;
            }

            if (await errorDialog.CountAsync() == 1 && await errorDialog.IsVisibleAsync())
            {
                var errorText = await errorDialog.InnerTextAsync();
                var dismiss = errorDialog.GetByRole(AriaRole.Button, new() { Name = "Tamam", Exact = true });
                if (await dismiss.CountAsync() == 1)
                    await dismiss.ClickAsync();

                if (errorText.Contains("Kayıtlı operasyon bulunamadı", StringComparison.OrdinalIgnoreCase))
                {
                    throw new CaniasAutomationException(
                        "Seçilen satır kayıtlı bir plan değil; kaydedilmemiş plan kopyalanamaz.");
                }

                throw new CaniasAutomationException("Canias kopyalama işlemini reddetti.");
            }

            await Task.Delay(200, cancellationToken);
        }

        throw new CaniasAutomationException("Aktivite Kopyala formu 15 saniye içinde açılmadı.");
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

    private enum CopyResultKind
    {
        Success,
        WorkLocationRequired,
        Error
    }

    private sealed record CopyResult(CopyResultKind Kind, string? Message = null);
}

public sealed class CaniasAutomationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
