using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Khadamat.Domain.Common;

/// <summary>
/// أدوات البحث الذكي للأسماء العربية وأرقام الهواتف (تطبيع الحروف، إزالة التشكيل، وتوحيد صيغ الأرقام).
/// </summary>
public static class SmartSearchHelper
{
    /// <summary>
    /// تطبيع النص للبحث الذكي:
    /// - تحويل الأرقام العربية/الفارسية إلى إنجليزية
    /// - توحيد الهمزات (أ، إ، آ -> ا) والتاء المربوطة (ة -> ه) والألف اللينة (ى -> ي)
    /// - إزالة التشكيل والمد (ـ)
    /// - توحيد المسافات والحروف الإنجليزية لحروف صغيرة
    /// </summary>
    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var withEnglishDigits = PhoneNumberHelper.ToEnglishDigits(input).Trim().ToLowerInvariant();
        var sb = new StringBuilder(withEnglishDigits.Length);
        bool lastWasSpace = false;

        foreach (char c in withEnglishDigits)
        {
            // تجاهل التشكيل العربي وعلامة التطويل (ـ)
            if ((c >= '\u064B' && c <= '\u065F') || c == '\u0670' || c == '\u0640')
                continue;

            char mapped = c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                'ؤ' => 'و',
                'ئ' => 'ي',
                _ => c
            };

            if (char.IsWhiteSpace(mapped))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                sb.Append(mapped);
                lastWasSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// استخراج الأرقام فقط مع إزالة كود الدولة المصري (20 / 0020) والصفر البادئ للمقارنة المرنة للهواتف.
    /// </summary>
    public static string ExtractComparablePhoneDigits(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;

        var english = PhoneNumberHelper.ToEnglishDigits(phone);
        var sb = new StringBuilder(english.Length);
        foreach (char c in english)
        {
            if (c >= '0' && c <= '9')
                sb.Append(c);
        }

        var digits = sb.ToString();
        if (string.IsNullOrEmpty(digits)) return string.Empty;

        if (digits.StartsWith("0020") && digits.Length > 4)
            digits = digits.Substring(4);
        else if (digits.StartsWith("20") && digits.Length >= 11)
            digits = digits.Substring(2);

        return digits.TrimStart('0');
    }

    /// <summary>
    /// فحص تطابق رقمين أو استعلام رقمي جزئي مع رقم هاتف.
    /// </summary>
    public static bool MatchPhone(string? phone, string? query)
    {
        if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(query))
            return false;

        var cleanPhone = ExtractComparablePhoneDigits(phone);
        var cleanQuery = ExtractComparablePhoneDigits(query);

        if (string.IsNullOrEmpty(cleanPhone) || string.IsNullOrEmpty(cleanQuery))
            return false;

        return cleanPhone.Contains(cleanQuery, StringComparison.Ordinal) ||
               (cleanQuery.Length >= 7 && cleanQuery.Contains(cleanPhone, StringComparison.Ordinal));
    }

    /// <summary>
    /// حساب درجة التطابق الذكي لعنصر مستخدم بناءً على الاستعلام متعدد الكلمات.
    /// يُرجع 0 إذا لم يطابق، وكلما ارتفعت الدرجة كان التطابق أدق.
    /// </summary>
    public static int ScoreUserMatch(
        string? query,
        string? fullName,
        string? phoneNumber,
        string? userName,
        string? email,
        string? businessName,
        string? cityName)
    {
        if (string.IsNullOrWhiteSpace(query)) return 1;

        var normQuery = NormalizeText(query);
        if (string.IsNullOrEmpty(normQuery)) return 1;

        var tokens = normQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return 1;

        var normName = NormalizeText(fullName);
        var normUser = NormalizeText(userName);
        var normEmail = NormalizeText(email);
        var normBusiness = NormalizeText(businessName);
        var normCity = NormalizeText(cityName);

        var combinedText = $"{normName} {normBusiness} {normUser} {normEmail} {normCity}";

        int totalScore = 0;

        foreach (var token in tokens)
        {
            int tokenScore = 0;

            bool isDigitHeavy = token.Count(char.IsDigit) >= 3;
            if (isDigitHeavy)
            {
                var qDigits = ExtractComparablePhoneDigits(token);
                var pDigits = ExtractComparablePhoneDigits(phoneNumber);
                var uDigits = ExtractComparablePhoneDigits(userName);

                if (!string.IsNullOrEmpty(qDigits))
                {
                    if (pDigits == qDigits || uDigits == qDigits)
                        tokenScore = Math.Max(tokenScore, 120);
                    else if (pDigits.EndsWith(qDigits, StringComparison.Ordinal) || uDigits.EndsWith(qDigits, StringComparison.Ordinal))
                        tokenScore = Math.Max(tokenScore, 100);
                    else if (pDigits.Contains(qDigits, StringComparison.Ordinal) || uDigits.Contains(qDigits, StringComparison.Ordinal))
                        tokenScore = Math.Max(tokenScore, 80);
                }
            }

            if (normName == token)
                tokenScore = Math.Max(tokenScore, 110);
            else if (normName.StartsWith(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 95);
            else if (normName.Contains(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 75);

            if (normBusiness == token)
                tokenScore = Math.Max(tokenScore, 90);
            else if (normBusiness.Contains(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 65);

            if (normUser.Contains(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 60);

            if (normEmail.Contains(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 50);

            if (normCity.Contains(token, StringComparison.Ordinal))
                tokenScore = Math.Max(tokenScore, 40);

            if (tokenScore == 0 && !combinedText.Contains(token, StringComparison.Ordinal))
                return 0; // يجب أن تطابق جميع كلمات البحث

            totalScore += tokenScore;
        }

        // مكافأة إضافية إذا طابق كامل الاسم أو كامل رقم الهاتف
        if (normName == normQuery) totalScore += 60;
        else if (normName.StartsWith(normQuery, StringComparison.Ordinal)) totalScore += 30;

        return totalScore;
    }
}
