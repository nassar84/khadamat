using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit.Abstractions;

namespace Khadamat.UnitTests;

public class UnitTest1
{
    private readonly ITestOutputHelper _output;

    public UnitTest1(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task TestServiceCardDrawer()
    {
        try
        {
            var service = new Service(1, 1, 1, "د/ وليد سمير الجزار Dental care clinic", "عيادة أسنان متخصصة في زراعة وتجميل الأسنان", "المنوفية - سرس الليان", 1);
            service.UpdateDetails("د/ وليد سمير الجزار Dental care clinic", "عيادة أسنان متخصصة", "المنوفية - سرس الليان", 100, "01012345678", null, "01012345678", null, null, "السبت - الخميس", "10 ص - 10 م");

            var logoPath = @"D:\DEV\khadamat-pre-upgrade\src\Khadamat.WebAPI\wwwroot\images\logo.png";
            var sourceImg = @"C:\Users\Administrator\.gemini\antigravity\brain\7ae614f4-3dd3-419a-a65d-9a2b800659db\.user_uploaded\media_1795858241701_aa0538f0.jpg";

            var service221 = new Service(1, 1, 1, "محمد زهران-صيانة اجهزة كهربائية.", "صيانة اجهزة منزلية", "المنوفية - سرس الليان", 1);
            service221.UpdateDetails("محمد زهران-صيانة اجهزة كهربائية.", "صيانة اجهزة منزلية", "المنوفية - سرس الليان", null, "01098118862", null, "01098118862", null, null, "يوميا", "10 ص - 10 م");

            var bytes = await ServiceCardDrawer.GenerateCardPngBytesAsync(
                service221,
                "https://khadamawy.eis-dev.com/share/service/221",
                sourceImg,
                logoPath
            );

            _output.WriteLine($"SUCCESS: bytes length = {bytes.Length}");
            await File.WriteAllBytesAsync(@"C:\Users\Administrator\.gemini\antigravity\brain\7ae614f4-3dd3-419a-a65d-9a2b800659db\test_card_221.png", bytes);
            Assert.True(bytes.Length > 0);
        }
        catch (Exception ex)
        {
            _output.WriteLine($"EXCEPTION: {ex.GetType().FullName}: {ex.Message}\n{ex.StackTrace}");
            throw;
        }
    }

    [Fact]
    public async Task TestCreateAnimatedGifAsync()
    {
        var logger = NullLogger<AnimatedImageService>.Instance;
        var service = new AnimatedImageService(logger);

        // Create 2 test image streams
        using var img1 = new Image<Rgba32>(200, 200, Color.Red);
        using var img2 = new Image<Rgba32>(200, 200, Color.Blue);

        using var ms1 = new MemoryStream();
        using var ms2 = new MemoryStream();
        await img1.SaveAsPngAsync(ms1);
        await img2.SaveAsPngAsync(ms2);
        ms1.Position = 0;
        ms2.Position = 0;

        var options = new Khadamat.Application.Interfaces.AnimatedImageOptions
        {
            MaxWidth = 400,
            MaxHeight = 400,
            DisplayDurationMs = 1500,
            TransitionDurationMs = 300,
            Transition = Khadamat.Application.Interfaces.ImageTransitionType.CrossFade
        };

        var gifBytes = await service.CreateAnimatedGifAsync(new[] { ms1, ms2 }, options);

        Assert.NotNull(gifBytes);
        Assert.True(gifBytes.Length > 0);
        // Verify GIF header 'GIF89a' or 'GIF87a'
        Assert.True(gifBytes[0] == (byte)'G' && gifBytes[1] == (byte)'I' && gifBytes[2] == (byte)'F');
        _output.WriteLine($"Animated GIF generated successfully, size: {gifBytes.Length} bytes");
    }
}
