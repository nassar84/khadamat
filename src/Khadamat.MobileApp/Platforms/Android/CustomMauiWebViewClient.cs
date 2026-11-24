using System;
using Android.Webkit;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using AWebView = Android.Webkit.WebView;

namespace Khadamat.MobileApp.Platforms.Android;

public class CustomMauiWebViewClient : MauiWebViewClient
{
    public CustomMauiWebViewClient(WebViewHandler handler) : base(handler)
    {
    }

    public override void OnReceivedSslError(AWebView? view, SslErrorHandler? handler, global::Android.Net.Http.SslError? error)
    {
        var url = error?.Url ?? view?.Url ?? "";
        Console.WriteLine($"[CustomMauiWebViewClient] SSL Error encountered for: {url} | PrimaryError: {error?.PrimaryError}");

        // Automatically proceed for our known server domains or private CA environments
        if (url.Contains("eis-dev.com", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("khadamawy", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("site4now.net", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("10.0.2.2", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"[CustomMauiWebViewClient] Proceeding with navigation despite SSL certificate warning for: {url}");
            handler?.Proceed();
        }
        else
        {
            base.OnReceivedSslError(view, handler, error);
        }
    }

    public override bool ShouldOverrideUrlLoading(AWebView? view, IWebResourceRequest? request)
    {
        var url = request?.Url?.ToString() ?? "";
        if (url.StartsWith("khadamat://", StringComparison.OrdinalIgnoreCase))
        {
            // Forward event to MAUI handler so Navigating event fires in WebContainerPage
            base.ShouldOverrideUrlLoading(view, request);
            // Always return true to tell Android WebView not to attempt network load of custom schemes
            return true;
        }
        return base.ShouldOverrideUrlLoading(view, request);
    }

    [Obsolete("deprecated in Android API 24")]
    public override bool ShouldOverrideUrlLoading(AWebView? view, string? url)
    {
        if (url != null && url.StartsWith("khadamat://", StringComparison.OrdinalIgnoreCase))
        {
            base.ShouldOverrideUrlLoading(view, url);
            return true;
        }
        return base.ShouldOverrideUrlLoading(view, url);
    }

    public override void OnReceivedError(AWebView? view, IWebResourceRequest? request, WebResourceError? error)
    {
        var url = request?.Url?.ToString() ?? "";
        if (url.StartsWith("khadamat://", StringComparison.OrdinalIgnoreCase))
        {
            // Suppress error display for internal bridge scheme calls
            return;
        }
        base.OnReceivedError(view, request, error);
    }

    [Obsolete("deprecated in Android API 23")]
    public override void OnReceivedError(AWebView? view, ClientError errorCode, string? description, string? failingUrl)
    {
        if (failingUrl != null && failingUrl.StartsWith("khadamat://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        base.OnReceivedError(view, errorCode, description, failingUrl);
    }
}
