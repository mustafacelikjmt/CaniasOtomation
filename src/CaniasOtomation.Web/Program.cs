using System.Text.Json.Serialization;
using CaniasOtomation.Web.Automation;
using CaniasOtomation.Web.Contracts;
using CaniasOtomation.Web.Security;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDataProtection()
    .SetApplicationName("CaniasOtomation");
builder.Services.AddSingleton<CredentialCookieService>();
builder.Services.AddSingleton<CaniasAutomationService>();
builder.Services.AddSingleton<AutomationJobQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AutomationJobQueue>());

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/profile", (HttpContext context, CredentialCookieService cookies, IConfiguration configuration) =>
{
    var saved = cookies.Read(context);
    var defaultUrl = configuration["Canias:DefaultUrl"]
        ?? "http://prod.ainos.com.tr:8080/CaniasWebClient/";

    return Results.Ok(new ProfileResponse(
        saved is not null,
        saved?.Username ?? string.Empty,
        saved?.BaseUrl ?? defaultUrl));
});

app.MapPost("/api/automation/jobs", async (
    StartAutomationRequest request,
    HttpContext context,
    CredentialCookieService cookies,
    AutomationJobQueue queue,
    CancellationToken cancellationToken) =>
{
    var validation = RequestValidator.Validate(request);
    if (validation.Count > 0)
    {
        return Results.ValidationProblem(validation);
    }

    var saved = cookies.Read(context);
    var password = string.IsNullOrEmpty(request.Password) ? saved?.Password : request.Password;
    if (string.IsNullOrEmpty(password))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["password"] = ["Parola gerekli. Kayıtlı parola bulunamadı."]
        });
    }

    var normalizedUrl = CaniasUrl.Normalize(request.BaseUrl);
    var credentials = new CaniasCredentials(normalizedUrl, request.Username.Trim(), password);

    if (request.RememberMe)
    {
        cookies.Write(context, credentials);
    }
    else
    {
        cookies.Delete(context);
    }

    var job = await queue.EnqueueAsync(
        new AutomationWork(credentials, request.WorkLocation, request.CopyCount, request.RowNumber),
        cancellationToken);

    return Results.Accepted($"/api/automation/jobs/{job.Id}", job);
});

app.MapGet("/api/automation/jobs/{id:guid}", (Guid id, AutomationJobQueue queue) =>
    queue.TryGet(id, out var job) ? Results.Ok(job) : Results.NotFound());

app.MapDelete("/api/automation/jobs/{id:guid}", (Guid id, AutomationJobQueue queue) =>
    queue.TryCancel(id) ? Results.Accepted() : Results.NotFound());

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Map("/error", () => Results.Problem("Beklenmeyen bir uygulama hatası oluştu."));

app.Run();

public partial class Program;
