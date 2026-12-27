using System;
using Microsoft.Data.SqlClient;

namespace IcsSchemaCompare.Core;

/// <summary>
/// Turns a connection or query failure into a short, plain reason the user can act on,
/// in Arabic or English, and always keeps the database's own words at the end.
/// </summary>
public static class SqlErrorText
{
    public static int NumberOf(Exception ex)
    {
        var e = ex;
        while (e != null)
        {
            if (e is SqlException sql) return sql.Number;
            e = e.InnerException;
        }
        return 0;
    }

    public static string Raw(Exception ex)
    {
        var e = ex;
        string last = ex.Message;
        while (e != null)
        {
            if (e is SqlException) return e.Message;
            last = e.Message;
            e = e.InnerException;
        }
        return last;
    }

    public static string Describe(Exception ex, bool arabic)
    {
        var raw = Raw(ex);
        var number = NumberOf(ex);
        string ar;
        string en;
        switch (number)
        {
            case -2:
                ar = "انتهت مدة المحاولة قبل رد السيرفر. جرّب مرة أخرى أو زوّد وقت الاتصال.";
                en = "The server did not answer in time. Try again or raise the connect timeout.";
                break;
            case 18456:
            case 18452:
                ar = "اسم المستخدم أو كلمة المرور غير صحيحة، أو السيرفر لا يسمح بهذا النوع من الدخول.";
                en = "Wrong user name or password, or the server does not allow this sign-in type.";
                break;
            case 4060:
                ar = "السيرفر رفض فتح قاعدة البيانات: إما غير موجودة أو ليس لك صلاحية عليها.";
                en = "The server refused to open the database: missing, or you have no permission on it.";
                break;
            case 911:
                ar = "قاعدة البيانات غير موجودة على هذا السيرفر. تأكد من الاسم أو اختَر من القائمة.";
                en = "That database does not exist on this server. Check the name or pick it from the list.";
                break;
            case 945:
            case 927:
            case 942:
                ar = "قاعدة البيانات غير متصلة الآن (offline) أو في حالة لا تسمح بالقراءة.";
                en = "The database is offline or in a state that does not allow reading.";
                break;
            case 229:
            case 230:
            case 262:
            case 297:
            case 300:
                ar = "الدخول تم لكن لا توجد صلاحية لقراءة تعريفات الـ schema. اطلب VIEW DEFINITION على قاعدة البيانات.";
                en = "Signed in, but no permission to read schema definitions. Ask for VIEW DEFINITION on the database.";
                break;
            case 53:
            case 40:
            case 10060:
            case 10061:
            case 11001:
                ar = "تعذر الوصول للسيرفر. تأكد من اسم السيرفر أو الـ instance، ومن الشبكة والمنفذ 1433.";
                en = "Could not reach the server. Check the server or instance name, the network and port 1433.";
                break;
            case 40615:
                ar = "السيرفر رفض الاتصال من هذا الجهاز (جدار ناري على السيرفر).";
                en = "The server refused the connection from this machine (server firewall).";
                break;
            case 233:
            case 10054:
                ar = "انقطع الاتصال بالسيرفر في النص. جرّب مرة أخرى.";
                en = "The connection dropped. Try again.";
                break;
            default:
                // the provider does not always give a usable number; read the words instead
                var probe = raw.ToLowerInvariant();
                if (probe.Contains("network-related") || probe.Contains("could not open a connection")
                    || probe.Contains("server was not found") || probe.Contains("no such host")
                    || probe.Contains("connection refused") || probe.Contains("actively refused"))
                {
                    ar = "تعذر الوصول للسيرفر. تأكد من اسم السيرفر أو الـ instance، ومن الشبكة والمنفذ 1433.";
                    en = "Could not reach the server. Check the server or instance name, the network and port 1433.";
                }
                else if (probe.Contains("login failed") || probe.Contains("18456"))
                {
                    ar = "اسم المستخدم أو كلمة المرور غير صحيحة، أو السيرفر لا يسمح بهذا النوع من الدخول.";
                    en = "Wrong user name or password, or the server does not allow this sign-in type.";
                }
                else if (probe.Contains("cannot open database"))
                {
                    ar = "السيرفر رفض فتح قاعدة البيانات: إما غير موجودة أو ليس لك صلاحية عليها.";
                    en = "The server refused to open the database: missing, or you have no permission on it.";
                }
                else if (probe.Contains("timeout") || probe.Contains("timed out"))
                {
                    ar = "انتهت مدة الانتظار قبل رد السيرفر.";
                    en = "Timed out waiting for the server.";
                }
                else if (ex is TimeoutException || ex is OperationCanceledException)
                {
                    ar = "انتهت مدة الانتظار قبل رد السيرفر.";
                    en = "Timed out waiting for the server.";
                }
                else
                {
                    ar = "تعذر إكمال العملية.";
                    en = "The operation could not be completed.";
                }
                break;
        }
        var head = arabic ? ar : en;
        return string.IsNullOrWhiteSpace(raw) ? head : head + Environment.NewLine + raw;
    }
}
