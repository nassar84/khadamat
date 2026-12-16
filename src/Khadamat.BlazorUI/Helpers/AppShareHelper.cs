using System.Threading.Tasks;
using Khadamat.BlazorUI.State;
using Khadamat.Shared.Interfaces;
using Microsoft.JSInterop;

namespace Khadamat.BlazorUI.Helpers;

public static class AppShareHelper
{
    public static string GetDownloadUrl(AppState state, string baseUri)
    {
        if (!string.IsNullOrEmpty(state.GooglePlayUrl)) return state.GooglePlayUrl;
        if (!string.IsNullOrEmpty(state.AppShareUrl)) return state.AppShareUrl;
        return "https://play.google.com/store/apps/details?id=com.nassar84.khadamawy";
    }

    public static string GetFacebookPageUrl(AppState state)
    {
        if (!string.IsNullOrWhiteSpace(state.FacebookUrl) &&
            !state.FacebookUrl.Contains("61590135956284") &&
            !state.FacebookUrl.Contains("1bpy2Jh2NF"))
        {
            return state.FacebookUrl.Trim();
        }
        return "https://www.facebook.com/khadamawyApp";
    }

    public static string GetInvitationText(AppState state, string baseUri)
    {
        var appName = !string.IsNullOrEmpty(state.AppNameAr) ? state.AppNameAr : (!string.IsNullOrEmpty(state.AppName) ? state.AppName : "خدماوي");
        var downloadUrl = GetDownloadUrl(state, baseUri);
        var fbUrl = GetFacebookPageUrl(state);
        return $"🌟 تعرّف على تطبيق ومنصة '{appName}' — دليلك الشامل للخدمات في منطقتك!\n" +
               "🔍 ابحث بسهولة عن أقرب مقدمي الخدمات المعتمدين (أطباء، فنيين، صيانة، توصيل، مطاعم، ومختلف المهن) وتواصل معهم مباشرة بدون أي وسيط أو عمولة.\n\n" +
               $"📱 كما تُعد منصة '{appName}' همزة الوصل بين أصحاب ومقدمي الخدمات والعملاء في منطقتهم مباشرة، لمساعدتك في الوصول لعملاء جدد وتوسيع نطاق أعمالك بدون أي وسيط أو عمولة! 🤝\n\n" +
               "🎁 التسجيل مجاناً تماماً، والاشتراك أول 3 شهور مجاناً 100% وبدون أي مصاريف إدارية أو عمولات!\n\n" +
               "عشان ننشر صفحتك ونفعل حسابك ويظهر نشاطك للناس فوراً، محتاجين منك ترسل لنا بياناتك كاملة هنا:\n\n" +
               "📝 استمارة انضمام مقدم أو صاحب خدمة (يرجى إرسال وتأكيد البيانات كاملة):\n" +
               "* الاسم الكريم / الاسم التجاري: ..........\n" +
               "* المهنة / التخصص أو نوع الخدمة: ..........\n" +
               "* العنوان أو نطاق تقديم الخدمة (المحافظة / المدينة / المنطقة أو اسم المحل/المقر إن وُجد): ..........\n" +
               "* أرقام التواصل الأساسية والواتساب: ..........\n" +
               "* رابط صفحة فيسبوك أو وسائل التواصل (إن وُجد): .....\n" +
               "* مواعيد وأيام العمل وسنين الخبرة: .....\n" +
               "* نبذة مختصرة أو أي معلومات إضافية تحب نكتبها في صفحتك لتعريف العملاء بنشاطك: .....\n\n" +
               "📸 فضلاً وليس أمراً، أرسل لنا هنا في نفس المحادثة:\n" +
               "✅ كارت العمل (Business Card) أو لوجو النشاط أو بطاقتك (إن وُجد)\n" +
               "✅ صورتك الشخصية أو شعار النشاط لو حابب يظهر على صفحتك\n" +
               "✅ صور أو فيديوهات أو نماذج من شغلك وخدماتك السابقة لإبراز تميزك وخبرتك للعملاء! 🌟💼\n\n" +
               "💬 كما يمكنك أيضاً مراسلتنا وتأكيد بياناتك مباشرة عبر رقم واتساب التطبيق:\n" +
               "📞 رقم واتساب خدماوي: 021065016032\n\n" +
               $"📱 رابط تحميل التطبيق من متجر Google Play:\n{downloadUrl}\n\n" +
               $"🌐 تصفح المنصة والموقع الإلكتروني:\nhttps://khadamawy.eis-dev.com\n\n" +
               $"📘 يسعدنا متابعتكم لصفحتنا الرسمية على فيسبوك لكل جديد:\n{fbUrl}";
    }

    public static string GetLogoUrl(AppState state)
    {
        return state.GetAbsoluteUrl(string.IsNullOrEmpty(state.AppLogo) ? "images/logo.png" : state.AppLogo);
    }

    public static async Task ShareAppAsync(IShareService? shareService, AppState state, string baseUri, IJSRuntime? js = null)
    {
        var appName = !string.IsNullOrEmpty(state.AppNameAr) ? state.AppNameAr : (!string.IsNullOrEmpty(state.AppName) ? state.AppName : "خدماوي");
        var logoUrl = GetLogoUrl(state);
        var text = GetInvitationText(state, baseUri);
        var title = $"مشاركة تطبيق {appName}";

        if (shareService != null)
        {
            await shareService.ShareImageWithTextAsync(logoUrl, text, title);
        }
        else if (js != null)
        {
            await js.InvokeVoidAsync("shareApp", title, text, "", logoUrl);
        }
    }
}
