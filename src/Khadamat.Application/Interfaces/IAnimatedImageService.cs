using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Khadamat.Application.Interfaces;

public enum ImageTransitionType
{
    CrossFade,
    SlideLeft,
    SlideRight,
    ZoomFade,
    FlashGlow
}

public class AnimatedImageOptions
{
    public ImageTransitionType Transition { get; set; } = ImageTransitionType.CrossFade;
    public int DisplayDurationMs { get; set; } = 2200;
    public int TransitionDurationMs { get; set; } = 500;
    public int MaxWidth { get; set; } = 1200;
    public int MaxHeight { get; set; } = 600;
    public int Quality { get; set; } = 78;
}

public interface IAnimatedImageService
{
    Task<byte[]> CreateAnimatedWebpAsync(IEnumerable<Stream> imageStreams, AnimatedImageOptions? options = null);
    Task<byte[]> CreateAnimatedGifAsync(IEnumerable<Stream> imageStreams, AnimatedImageOptions? options = null);
}
