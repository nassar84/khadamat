using Khadamat.Domain.Common;
using Khadamat.Shared.Interfaces;
using Khadamat.MobileApp.Helpers;
using Khadamat.MobileApp.Views.Popups;

namespace Khadamat.MobileApp.Services;

public class PhoneService : IPhoneService
{
    public bool CanMakePhoneCalls => PhoneDialer.Default.IsSupported;

    public async Task MakePhoneCallAsync(string phoneNumber)
    {
        try
        {
            if (!CanMakePhoneCalls)
            {
                await KhadamatDialogHelper.ShowErrorAsync("تنبيه", "المكالمات الهاتفية غير مدعومة على هذا الجهاز");
                return;
            }

            // Clean phone number for call
            var cleanPhone = PhoneNumberHelper.NormalizeForCall(phoneNumber);

            if (string.IsNullOrEmpty(cleanPhone))
            {
                await KhadamatDialogHelper.ShowErrorAsync("خطأ", "رقم الهاتف غير صحيح");
                return;
            }

            PhoneDialer.Default.Open(cleanPhone);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Phone call error: {ex.Message}");
            await KhadamatDialogHelper.ShowErrorAsync("خطأ", "تعذر إجراء المكالمة");
        }
    }

    public async Task SendSmsAsync(string phoneNumber, string message)
    {
        try
        {
            if (!Sms.Default.IsComposeSupported)
            {
                await KhadamatDialogHelper.ShowErrorAsync("تنبيه", "الرسائل النصية غير مدعومة على هذا الجهاز");
                return;
            }

            var cleanPhone = PhoneNumberHelper.NormalizeForCall(phoneNumber);
            var smsMessage = new SmsMessage(message, new[] { cleanPhone });
            await Sms.Default.ComposeAsync(smsMessage);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SMS error: {ex.Message}");
            await KhadamatDialogHelper.ShowErrorAsync("خطأ", "تعذر إرسال الرسالة");
        }
    }

    public async Task OpenWhatsAppChatAsync(string phoneNumber, string? message = null)
    {
        try
        {
            var cleanWhatsApp = PhoneNumberHelper.NormalizeForWhatsApp(phoneNumber);

            if (string.IsNullOrEmpty(cleanWhatsApp))
            {
                await KhadamatDialogHelper.ShowErrorAsync("خطأ", "رقم واتساب غير صحيح");
                return;
            }

            var whatsappUrl = PhoneNumberHelper.GetWhatsAppUrl(cleanWhatsApp, message);
            var uri = new Uri(whatsappUrl);
            var canOpen = await Launcher.Default.CanOpenAsync(uri);

            if (canOpen)
            {
                await Launcher.Default.OpenAsync(uri);
            }
            else
            {
                // Try opening WhatsApp app directly
                var textParam = !string.IsNullOrWhiteSpace(message) ? $"&text={Uri.EscapeDataString(message)}" : "";
                var appUri = new Uri($"whatsapp://send?phone={cleanWhatsApp}{textParam}");
                await Launcher.Default.OpenAsync(appUri);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WhatsApp error: {ex.Message}");
            
            bool installWhatsApp = await KhadamatDialogHelper.ShowConfirmAsync(
                "واتساب غير مثبت",
                "يبدو أن تطبيق واتساب غير مثبت على جهازك. هل تريد الانتقال لتثبيته الآن؟",
                "نعم، تثبيت",
                "إلغاء",
                MobileDialogType.Info
            );

            if (installWhatsApp)
            {
                var storeUrl = DeviceInfo.Platform == DevicePlatform.Android
                    ? "https://play.google.com/store/apps/details?id=com.whatsapp"
                    : "https://apps.apple.com/app/whatsapp-messenger/id310633997";

                await Launcher.Default.OpenAsync(new Uri(storeUrl));
            }
        }
    }

    public async Task<bool> IsWhatsAppInstalledAsync()
    {
        try
        {
            var uri = new Uri("whatsapp://");
            return await Launcher.Default.CanOpenAsync(uri);
        }
        catch
        {
            return false;
        }
    }
}
