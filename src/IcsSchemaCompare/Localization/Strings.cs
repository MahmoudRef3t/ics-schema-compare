using System.ComponentModel;

namespace IcsSchemaCompare.Localization;

public sealed class Strings : INotifyPropertyChanged
{
    public bool IsArabic { get; private set; } = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetArabic(bool arabic)
    {
        IsArabic = arabic;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private string T(string ar, string en) => IsArabic ? ar : en;

    public string AppName => "ICS Schema Compare";
    public string ProjectsText => "Projects";
    public string DayText => T("نهاري", "Light");
    public string NightText => T("ليلي", "Dark");
    public string CompareText => T("مقارنة", "Compare");
    public string RefreshText => T("تحديث", "Refresh");
    public string SourceText => T("المصدر", "Source");
    public string TargetText => T("الهدف", "Target");
    public string SourceTargetHint => "SOURCE → TARGET";
    public string LastCompareText => T("آخر مقارنة", "Last compare");
    public string NeverCompared => T("لسه ما اتعملتش مقارنة", "Not compared yet");
    public string PickConnectionText => T("اضغط لاختيار الاتصال", "Click to connect");
    public string NotConnectedText => T("لم يتم اختيار اتصال", "Not connected");
    public string ResultTitleText => T("نتيجة المقارنة", "Comparison result");
    public string DiffWordText => T("اختلاف من", "differences of");
    public string ObjectWordText => T("عنصر", "object");
    public string ObjectsWordText(int count) => IsArabic ? "عنصر" : (count == 1 ? "object" : "objects");
    public string LinesChangedWordText(int count) => IsArabic ? (count == 1 ? "سطر متغير" : "أسطر متغيرة") : (count == 1 ? "line changed" : "lines changed");
    /// <summary>Isolates a number so it keeps its own direction inside an Arabic sentence.</summary>
    public static string N(int value) => "\u2066" + value.ToString("N0") + "\u2069";
    public string StatusTitleText => T("الحالة", "Status");
    public string DifferentText => T("مختلف", "Different");
    public string OnlyInSourceText => T("في المصدر فقط", "Source only");
    public string OnlyInTargetText => T("في الهدف فقط", "Target only");
    public string SameText => T("متطابق (مخفي)", "Identical (hidden)");
    public string ShowSameText => T("إظهار المتطابق", "Show identical");
    public string SearchHintText => T("ابحث في الأسماء…", "Search names…");
    public string SortedByNameText => T("مرتب بالاسم", "Sorted by name");
    public string ColObjectText => "OBJECT";
    public string ColSchemaText => "SCHEMA";
    public string ColStatusText => "STATUS";
    public string TabSyncText => "Sync Script";
    public string TabUndoText => "Undo Script";
    public string TabReportText => T("التقرير", "Report");
    public string LinesChangedText => T("أسطر مغيرة", "lines changed");
    public string LinesWordText => T("سطر", "lines");
    public string CopyText => T("نسخ", "Copy");
    public string SaveText => T("حفظ .sql", "Save .sql");
    public string ExecuteText => T("تنفيذ على الهدف", "Run on target");
    public string SelectedText => T("مختارة", "selected");
    public string ReadyText => T("جاهزة", "ready");
    public string UndoScriptText => "↺ Undo Script";
    public string IdleText => T("جاهز", "Ready");
    public string ReadingText => T("جاري قراءة الديزاين…", "Reading schema…");
    public string ComparingText => T("جاري المقارنة…", "Comparing…");
    public string ExecutingText => T("جاري التنفيذ…", "Executing…");
    public string DoneText => T("تم", "Done");
    public string FailedText => T("فشل", "Failed");
    public string OkText => T("نجح", "OK");
    public string NoDifferencesText => T("لا توجد اختلافات", "No differences");
    public string SelectAllText => T("تحديد الكل", "Select all");
    public string ReportEmptyText => T("لسه ما اتنفذش أي سكربت", "Nothing executed yet");
    public string UndoTitleText => T("Undo Script — بيتحفظ على القرص قبل التنفيذ", "Undo Script — written to disk before execution");
    public string ReportColObjectText => "object";
    public string ReportColStatusText => T("الحالة", "Status");
    public string ReportColMessageText => T("الرسالة", "Message");
    public string ConnectionTitleText => T("بيانات الاتصال", "Connection");
    public string ServerText => T("السيرفر", "Server");
    public string DatabaseText => T("قاعدة البيانات", "Database");
    public string WindowsAuthText => "Windows Authentication";
    public string SqlAuthText => "SQL Server Authentication";
    public string UserText => T("اسم المستخدم", "User name");
    public string PasswordText => T("كلمة المرور", "Password");
    public string TestText => T("اختبار الاتصال", "Test connection");
    public string SaveConnText => T("حفظ الاتصال", "Save connection");
    public string OkButtonText => T("موافق", "OK");
    public string CancelButtonText => T("إلغاء", "Cancel");
    public string ChooseDbText => T("اختر قاعدة البيانات", "Choose database");
    public string ErrorText => T("خطأ", "Error");
    public string BusyText => T("جاري التحميل…", "Loading…");
    public string PreviewText => T("معاينة", "Preview");
    public string AllTypesText => T("كل الأنواع", "All types");
    public string NoConnectionTitle => T("لازم تحدد المصدر والهدف الأول", "Set the source and target first");
    public string SavedText => T("تم الحفظ", "Saved");
    public string CopiedText => T("تم النسخ", "Copied");
}
