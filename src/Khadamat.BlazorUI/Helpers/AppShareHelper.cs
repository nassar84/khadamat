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
        return "https://www.facebook.com/1449319534921261";
    }

    public static string GetInvitationText(AppState state, string baseUri)
    {
        var appName = !string.IsNullOrEmpty(state.AppNameAr) ? state.AppNameAr : (!string.IsNullOrEmpty(state.AppName) ? state.AppName : "خدماوي");
        var downloadUrl = GetDownloadUrl(state, baseUri);
        var fbUrl = GetFacebookPageUrl(state);
        return $"📱 منصة وتطبيق {appName} — دليلك الشامل لخدمات بلدك!\n\n" +
               "تواصل مباشرة مع أمهر الحرفيين والمهنيين ومقدمي الخدمات بكل سهولة وأمان وبدون أي وسيط أو عمولة.\n\n" +
               "🎁 بشرى سارة: التسجيل مجاناً تماماً، والاشتراك أول 3 شهور مجاناً 100% لجميع مقدمي الخدمات والعملاء!\n\n" +
               $"📱 رابط تحميل التطبيق من متجر Google Play:\n{downloadUrl}\n\n" +
               $"🌐 أو تصفح المنصة ورابط التحميل المباشر:\nhttps://khadamawy.eis-dev.com\n\n" +
               $"👍 تابعوا صفحتنا الرسمية على فيسبوك لكل جديد:\n{fbUrl}";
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
