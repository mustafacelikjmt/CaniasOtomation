namespace CaniasOtomation.Web.Automation;

public static class CaniasSelectors
{
    public const string Username = "#username";
    public const string Password = "#password";
    public const string CopyButton = "button[id$='COPY']";
    public const string WorkLocation = "select[id$='ANSTMPPRDOPR_ANSWORKTYPE']";
    public const string CopyDialog = "[role='dialog']";
    public const string DialogOkButton = "button[id$='OK']";
    public const string DialogCancelButton = "button[id$='CANCEL']";

    public static string PlanRowCell(int zeroBasedRow) =>
        $"div[id*='OPRLIST--{zeroBasedRow}-_1']";
}
