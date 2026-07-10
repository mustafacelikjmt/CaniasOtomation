using System.Text.Json;
using CaniasOtomation.Web.Contracts;
using Microsoft.AspNetCore.DataProtection;

namespace CaniasOtomation.Web.Security;

public sealed class CredentialCookieService(IDataProtectionProvider dataProtectionProvider)
{
    private const string CookieName = "CaniasOtomation.Credentials";
    private readonly IDataProtector _protector = dataProtectionProvider.CreateProtector(
        "CaniasOtomation.CredentialCookie.v1");

    public CaniasCredentials? Read(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var protectedValue))
            return null;

        try
        {
            var json = _protector.Unprotect(protectedValue);
            return JsonSerializer.Deserialize<CaniasCredentials>(json);
        }
        catch
        {
            context.Response.Cookies.Delete(CookieName);
            return null;
        }
    }

    public void Write(HttpContext context, CaniasCredentials credentials)
    {
        var protectedValue = _protector.Protect(JsonSerializer.Serialize(credentials));
        context.Response.Cookies.Append(CookieName, protectedValue, CookieOptions(context));
    }

    public void Delete(HttpContext context) =>
        context.Response.Cookies.Delete(CookieName, CookieOptions(context));

    private static CookieOptions CookieOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        IsEssential = true,
        MaxAge = TimeSpan.FromDays(180),
        Path = "/"
    };
}
