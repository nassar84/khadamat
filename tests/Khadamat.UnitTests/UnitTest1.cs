using Khadamat.Domain.Entities;
using Khadamat.Infrastructure.Services;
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

            var bytes = await ServiceCardDrawer.GenerateCardPngBytesAsync(
                service,
                "https://khadamawy.eis-dev.com/share/service/220",
                null,
                null
            );

            _output.WriteLine($"SUCCESS: bytes length = {bytes.Length}");
            Assert.True(bytes.Length > 0);
        }
        catch (Exception ex)
        {
            _output.WriteLine($"EXCEPTION: {ex.GetType().FullName}: {ex.Message}\n{ex.StackTrace}");
            throw;
        }
    }
}
