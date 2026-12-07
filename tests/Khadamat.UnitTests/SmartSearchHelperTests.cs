using Khadamat.Domain.Common;
using Xunit;

namespace Khadamat.UnitTests;

public class SmartSearchHelperTests
{
    [Fact]
    public void NormalizeText_NormalizesArabicLettersAndDiacritics()
    {
        var normalized = SmartSearchHelper.NormalizeText("أَحْمَد إِبْرَاهِيم طَهَ مُصْطَفَى");
        Assert.Equal("احمد ابراهيم طه مصطفي", normalized);
    }

    [Fact]
    public void MatchPhone_MatchesEgyptianAndArabicDigitFormats()
    {
        Assert.True(SmartSearchHelper.MatchPhone("01012345678", "٠١٠١٢٣٤٥٦٧٨"));
        Assert.True(SmartSearchHelper.MatchPhone("01012345678", "+201012345678"));
        Assert.True(SmartSearchHelper.MatchPhone("201012345678", "1012345678"));
        Assert.True(SmartSearchHelper.MatchPhone("01012345678", "5678"));
        Assert.False(SmartSearchHelper.MatchPhone("01012345678", "9999"));
    }

    [Fact]
    public void ScoreUserMatch_SupportsMultiTokenAcrossFieldsAndRanksExactMatchesHigher()
    {
        int exactScore = SmartSearchHelper.ScoreUserMatch(
            "احمد علي",
            "أحمد علي",
            "01011112222",
            "ahmed",
            "ahmed@example.com",
            null,
            "المنصورة");

        int partialMultiFieldScore = SmartSearchHelper.ScoreUserMatch(
            "احمد المنصوره",
            "أحمد محمود",
            "01011112222",
            "ahmed2",
            "ahmed2@example.com",
            null,
            "المنصورة");

        int noMatchScore = SmartSearchHelper.ScoreUserMatch(
            "احمد الاسكندرية",
            "أحمد محمود",
            "01011112222",
            "ahmed2",
            "ahmed2@example.com",
            null,
            "المنصورة");

        Assert.True(exactScore > partialMultiFieldScore);
        Assert.True(partialMultiFieldScore > 0);
        Assert.Equal(0, noMatchScore);
    }
}
