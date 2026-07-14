namespace CaniasOtomation.Web.Automation;

public static class CaniasSelectors
{
    public const string Username = "#username";
    public const string Password = "#password";
    public const string CopyButtonCandidates = "button[id$='COPY']";
    public const string CopyDialog = "[role='dialog']";
    public const string DialogOkButton = "button[id$='OK']";
    public const string DialogCancelButton = "button[id$='CANCEL']";
    public const string CopyWarningText = "DOĞRU PROJE ADIMINI";
    public const string CopySuccessText = "Eklendi, Listeyi yenileyiniz.";
    public const string WorkLocationRequiredText = "ÇALIŞMA YERİNİ SEÇİNİZ";
    public const string UserMenuTrigger = ".top-bar-usermenu .ant-dropdown-trigger";
    public const string LogoutConfirmationText = "Çıkmak istediğinize emin misiniz?";

    public static string CopyButton(string screenPrefix) =>
        $"button[id^='{screenPrefix}__'][id$='COPY']";

    public static string SearchButton(string screenPrefix) =>
        $"button[id^='{screenPrefix}__'][id$='SEARCH']";

    public static string PreviousWeekButton(string screenPrefix) =>
        $"button[id^='{screenPrefix}__'][id$='BTNCALCWEEKPRE']";

    public static string WeekNumber(string screenPrefix) =>
        $"input[id^='{screenPrefix}__'][id$='SCWEEK']";

    public static string WorkLocation(string screenPrefix) =>
        $"select[id^='{screenPrefix}__'][id$='ANSTMPPRDOPR_ANSWORKTYPE']";

    public static string PlanRowHeader(string screenPrefix, int zeroBasedRow) =>
        $"div[id^='{screenPrefix}__'][id*='OPRLIST--{zeroBasedRow}-_0']";

    public static string PlanRowFirstCell(string screenPrefix, int zeroBasedRow) =>
        $"div[id^='{screenPrefix}__'][id*='OPRLIST--{zeroBasedRow}-_1']";
}
