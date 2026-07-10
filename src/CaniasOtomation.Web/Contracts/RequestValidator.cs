namespace CaniasOtomation.Web.Contracts;

public static class RequestValidator
{
    public static Dictionary<string, string[]> Validate(StartAutomationRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (!CaniasUrl.TryNormalize(request.BaseUrl, out _))
            errors["baseUrl"] = ["Geçerli bir HTTP veya HTTPS Canias adresi girin."];
        if (string.IsNullOrWhiteSpace(request.Username))
            errors["username"] = ["Kullanıcı adı gerekli."];
        if (request.CopyCount is < 1 or > 50)
            errors["copyCount"] = ["Kopyalama adedi 1 ile 50 arasında olmalı."];
        if (request.RowNumber is < 1 or > 500)
            errors["rowNumber"] = ["Satır numarası 1 ile 500 arasında olmalı."];
        if (!Enum.IsDefined(request.WorkLocation))
            errors["workLocation"] = ["Çalışma yeri yalnızca Ofiste veya Uzaktan olabilir."];

        return errors;
    }
}

public static class CaniasUrl
{
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        normalized = uri.AbsoluteUri.EndsWith('/') ? uri.AbsoluteUri : $"{uri.AbsoluteUri}/";
        return true;
    }

    public static string Normalize(string value) =>
        TryNormalize(value, out var normalized)
            ? normalized
            : throw new ArgumentException("Geçersiz Canias adresi.", nameof(value));
}
