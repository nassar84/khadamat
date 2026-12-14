using Khadamat.Application.DTOs;

namespace Khadamat.BlazorUI.Helpers;

public static class AdImageSelector
{
    private static readonly string[] TransitionClasses =
    {
        "ad-trans-fade",
        "ad-trans-slide-left",
        "ad-trans-slide-right",
        "ad-trans-zoom",
        "ad-trans-flip"
    };

    public static List<string> SelectWeightedImages(EnhancedAdDto ad, int maxCount = 5)
    {
        if (ad.Images == null || !ad.Images.Any())
        {
            return !string.IsNullOrEmpty(ad.ImageUrl)
                ? new List<string> { ad.ImageUrl }
                : new List<string>();
        }

        var pool = ad.Images
            .Where(i => !string.IsNullOrWhiteSpace(i.ImageUrl))
            .Select(i => new { Url = i.ImageUrl!, Weight = Math.Max(1, i.PriorityPoints) })
            .ToList();

        if (pool.Count <= maxCount)
        {
            return pool.OrderBy(_ => Random.Shared.Next()).Select(x => x.Url).ToList();
        }

        var selected = new List<string>();
        var remaining = pool.ToList();

        for (int k = 0; k < maxCount && remaining.Any(); k++)
        {
            int totalWeight = remaining.Sum(x => x.Weight);
            int roll = Random.Shared.Next(totalWeight);
            int cumulative = 0;

            for (int i = 0; i < remaining.Count; i++)
            {
                cumulative += remaining[i].Weight;
                if (roll < cumulative)
                {
                    selected.Add(remaining[i].Url);
                    remaining.RemoveAt(i);
                    break;
                }
            }
        }

        return selected;
    }

    public static string GetRandomTransitionClass()
    {
        return TransitionClasses[Random.Shared.Next(TransitionClasses.Length)];
    }
}
