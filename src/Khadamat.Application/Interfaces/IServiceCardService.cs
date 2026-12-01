using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Khadamat.Application.Interfaces;

public class BatchCardRegenResultDto
{
    public int ProcessedCount { get; set; }
    public int SuccessCount { get; set; }
    public int FailedCount { get; set; }
    public List<string> Messages { get; set; } = new();
}

public interface IServiceCardService
{
    /// <summary>
    /// Generates or refreshes the 1200x630 branded service card image.
    /// If force is true, removes any existing cached card and regenerates fresh.
    /// Returns the relative web URL for the card image with timestamp query.
    /// </summary>
    Task<string?> GenerateCardAsync(int serviceId, bool force = false, CancellationToken ct = default);

    /// <summary>
    /// Invalidates and deletes any cached card and OG image files for the given service.
    /// </summary>
    Task<bool> InvalidateCardAsync(int serviceId, CancellationToken ct = default);

    /// <summary>
    /// Batch regenerates cards for services.
    /// </summary>
    Task<BatchCardRegenResultDto> BatchRegenerateCardsAsync(int maxCount = 50, bool onlyStale = false, CancellationToken ct = default);
}
