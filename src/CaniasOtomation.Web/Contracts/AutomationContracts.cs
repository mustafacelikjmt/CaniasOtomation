namespace CaniasOtomation.Web.Contracts;

public enum WorkLocation
{
    Office,
    Remote
}

public enum AutomationJobState
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

public sealed record StartAutomationRequest(
    string BaseUrl,
    string Username,
    string? Password,
    bool RememberMe,
    WorkLocation WorkLocation,
    int CopyCount,
    int RowNumber);

public sealed record ProfileResponse(bool HasSavedCredentials, string Username, string BaseUrl);

public sealed record AutomationJobResponse(
    Guid Id,
    AutomationJobState State,
    string Message,
    int CompletedCopies,
    int TotalCopies,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt);

public sealed record CaniasCredentials(string BaseUrl, string Username, string Password);

public sealed record AutomationWork(
    CaniasCredentials Credentials,
    WorkLocation WorkLocation,
    int CopyCount,
    int RowNumber);
