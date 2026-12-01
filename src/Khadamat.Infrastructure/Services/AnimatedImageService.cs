using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Khadamat.Application.Interfaces;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Khadamat.Infrastructure.Services;

public class AnimatedImageService : IAnimatedImageService
{
    private readonly ILogger<AnimatedImageService> _logger;

    public AnimatedImageService(ILogger<AnimatedImageService> logger)
    {
        _logger = logger;
    }

    public async Task<byte[]> CreateAnimatedWebpAsync(IEnumerable<Stream> imageStreams, AnimatedImageOptions? options = null)
    {
        options ??= new AnimatedImageOptions();

        var streamList = imageStreams.ToList();
        if (streamList.Count < 2)
            throw new ArgumentException("At least 2 image streams are required to generate an animated image.", nameof(imageStreams));

        var loadedImages = new List<Image<Rgba32>>();
        try
        {
            // 1. Load and orient all images
            foreach (var stream in streamList)
            {
                if (stream.CanSeek)
                    stream.Position = 0;

                var img = await Image.LoadAsync<Rgba32>(stream);
                img.Mutate(x =>
                {
                    x.AutoOrient();
                    var sz = x.GetCurrentSize();
                    if (sz.Width > options.MaxWidth || sz.Height > options.MaxHeight)
                    {
                        x.Resize(new ResizeOptions
                        {
                            Size = new Size(options.MaxWidth, options.MaxHeight),
                            Mode = ResizeMode.Max,
                            Sampler = KnownResamplers.Bicubic
                        });
                    }
                });
                loadedImages.Add(img);
            }

            // 2. Determine common canvas dimensions
            int targetWidth = options.MaxWidth;
            int targetHeight = options.MaxHeight;

            var first = loadedImages[0];
            double firstAspect = (double)first.Width / first.Height;

            // Target dimensions based on first image aspect ratio, capped by max
            if (firstAspect >= 1.0)
            {
                targetWidth = Math.Min(options.MaxWidth, first.Width);
                targetHeight = (int)Math.Round(targetWidth / firstAspect);
                if (targetHeight > options.MaxHeight)
                {
                    targetHeight = options.MaxHeight;
                    targetWidth = (int)Math.Round(targetHeight * firstAspect);
                }
            }
            else
            {
                targetHeight = Math.Min(options.MaxHeight, first.Height);
                targetWidth = (int)Math.Round(targetHeight * firstAspect);
                if (targetWidth > options.MaxWidth)
                {
                    targetWidth = options.MaxWidth;
                    targetHeight = (int)Math.Round(targetWidth / firstAspect);
                }
            }

            // Ensure dimensions are positive and even numbers for WebP optimal encoding
            targetWidth = Math.Max(200, (targetWidth / 2) * 2);
            targetHeight = Math.Max(150, (targetHeight / 2) * 2);

            // 3. Resize all images to uniform canvas size using high-quality Crop mode
            var normalizedImages = new List<Image<Rgba32>>();
            foreach (var img in loadedImages)
            {
                var norm = img.Clone(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetWidth, targetHeight),
                    Mode = ResizeMode.Crop,
                    Sampler = KnownResamplers.Lanczos3
                }));
                normalizedImages.Add(norm);
            }

            // 4. Build animated image
            using var animated = new Image<Rgba32>(targetWidth, targetHeight);
            animated.Metadata.GetWebpMetadata().RepeatCount = 0; // Infinite loop

            int displayDelay = Math.Clamp(options.DisplayDurationMs, 1000, 6000);
            int transSteps = Math.Clamp(options.TransitionDurationMs / 80, 4, 8);
            uint stepDelay = (uint)Math.Clamp(options.TransitionDurationMs / transSteps, 50, 120);

            bool isFirstFrame = true;

            for (int i = 0; i < normalizedImages.Count; i++)
            {
                var current = normalizedImages[i];
                var next = normalizedImages[(i + 1) % normalizedImages.Count];

                // --- Add Main Display Frame ---
                using (var mainFrame = current.Clone())
                {
                    mainFrame.Frames.RootFrame.Metadata.GetWebpMetadata().FrameDelay = (uint)displayDelay;
                    if (isFirstFrame)
                    {
                        animated.Frames.InsertFrame(0, mainFrame.Frames.RootFrame);
                        animated.Frames.RemoveFrame(animated.Frames.Count - 1); // remove default frame
                        isFirstFrame = false;
                    }
                    else
                    {
                        animated.Frames.AddFrame(mainFrame.Frames.RootFrame);
                    }
                }

                // --- Add Transition Frames ---
                GenerateTransitionFrames(animated, current, next, targetWidth, targetHeight, options.Transition, transSteps, stepDelay);
            }

            // 5. Clean up normalized images
            foreach (var norm in normalizedImages)
                norm.Dispose();

            // 6. Encode to Animated WebP
            using var outputMs = new MemoryStream();
            var encoder = new WebpEncoder
            {
                FileFormat = WebpFileFormatType.Lossy,
                Quality = Math.Clamp(options.Quality, 65, 88),
                TransparentColorMode = WebpTransparentColorMode.Preserve,
                Method = WebpEncodingMethod.Fastest
            };

            await animated.SaveAsWebpAsync(outputMs, encoder);
            _logger.LogInformation("Generated animated WebP with {Frames} frames ({SizeKb:F1} KB) using {Transition}",
                animated.Frames.Count, outputMs.Length / 1024.0, options.Transition);

            return outputMs.ToArray();
        }
        finally
        {
            foreach (var img in loadedImages)
                img.Dispose();
        }
    }

    public async Task<byte[]> CreateAnimatedGifAsync(IEnumerable<Stream> imageStreams, AnimatedImageOptions? options = null)
    {
        options ??= new AnimatedImageOptions();

        var streamList = imageStreams.ToList();
        if (streamList.Count < 2)
            throw new ArgumentException("At least 2 image streams are required to generate an animated image.", nameof(imageStreams));

        var loadedImages = new List<Image<Rgba32>>();
        try
        {
            // 1. Load and orient all images
            foreach (var stream in streamList)
            {
                if (stream.CanSeek)
                    stream.Position = 0;

                var img = await Image.LoadAsync<Rgba32>(stream);
                img.Mutate(x =>
                {
                    x.AutoOrient();
                    var sz = x.GetCurrentSize();
                    if (sz.Width > options.MaxWidth || sz.Height > options.MaxHeight)
                    {
                        x.Resize(new ResizeOptions
                        {
                            Size = new Size(options.MaxWidth, options.MaxHeight),
                            Mode = ResizeMode.Max,
                            Sampler = KnownResamplers.Bicubic
                        });
                    }
                });
                loadedImages.Add(img);
            }

            // 2. Determine common canvas dimensions
            int targetWidth = options.MaxWidth;
            int targetHeight = options.MaxHeight;

            var first = loadedImages[0];
            double firstAspect = (double)first.Width / first.Height;

            if (firstAspect >= 1.0)
            {
                targetWidth = Math.Min(options.MaxWidth, first.Width);
                targetHeight = (int)Math.Round(targetWidth / firstAspect);
                if (targetHeight > options.MaxHeight)
                {
                    targetHeight = options.MaxHeight;
                    targetWidth = (int)Math.Round(targetHeight * firstAspect);
                }
            }
            else
            {
                targetHeight = Math.Min(options.MaxHeight, first.Height);
                targetWidth = (int)Math.Round(targetHeight * firstAspect);
                if (targetWidth > options.MaxWidth)
                {
                    targetWidth = options.MaxWidth;
                    targetHeight = (int)Math.Round(targetWidth / firstAspect);
                }
            }

            // Ensure dimensions are positive and even numbers for GIF optimal display
            targetWidth = Math.Max(200, (targetWidth / 2) * 2);
            targetHeight = Math.Max(150, (targetHeight / 2) * 2);

            // 3. Resize all images to uniform canvas size using high-quality Crop mode
            var normalizedImages = new List<Image<Rgba32>>();
            foreach (var img in loadedImages)
            {
                var norm = img.Clone(ctx => ctx.Resize(new ResizeOptions
                {
                    Size = new Size(targetWidth, targetHeight),
                    Mode = ResizeMode.Crop,
                    Sampler = KnownResamplers.Lanczos3
                }));
                normalizedImages.Add(norm);
            }

            // 4. Build animated GIF
            using var animated = new Image<Rgba32>(targetWidth, targetHeight);
            animated.Metadata.GetGifMetadata().RepeatCount = 0; // Infinite loop

            int displayDurationMs = Math.Clamp(options.DisplayDurationMs, 1000, 6000);
            int transSteps = Math.Clamp(options.TransitionDurationMs / 120, 2, 4); // Optimal frame count for GIF file size
            int stepDelayMs = Math.Clamp(options.TransitionDurationMs / Math.Max(1, transSteps), 80, 200);

            // GIF frame delay is measured in hundredths of a second (centiseconds)
            int displayCentiseconds = Math.Max(1, displayDurationMs / 10);
            int stepCentiseconds = Math.Max(1, stepDelayMs / 10);

            bool isFirstFrame = true;

            for (int i = 0; i < normalizedImages.Count; i++)
            {
                var current = normalizedImages[i];
                var next = normalizedImages[(i + 1) % normalizedImages.Count];

                // --- Add Main Display Frame ---
                using (var mainFrame = current.Clone())
                {
                    mainFrame.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = displayCentiseconds;
                    if (isFirstFrame)
                    {
                        animated.Frames.InsertFrame(0, mainFrame.Frames.RootFrame);
                        animated.Frames.RemoveFrame(animated.Frames.Count - 1); // remove initial default blank frame
                        isFirstFrame = false;
                    }
                    else
                    {
                        animated.Frames.AddFrame(mainFrame.Frames.RootFrame);
                    }
                }

                // --- Add Transition Frames ---
                GenerateGifTransitionFrames(animated, current, next, targetWidth, targetHeight, options.Transition, transSteps, stepCentiseconds);
            }

            // 5. Clean up normalized images
            foreach (var norm in normalizedImages)
                norm.Dispose();

            // 6. Encode to Animated GIF
            using var outputMs = new MemoryStream();
            var encoder = new GifEncoder
            {
                ColorTableMode = GifColorTableMode.Global
            };

            await animated.SaveAsGifAsync(outputMs, encoder);
            _logger.LogInformation("Generated animated GIF with {Frames} frames ({SizeKb:F1} KB) using {Transition}",
                animated.Frames.Count, outputMs.Length / 1024.0, options.Transition);

            return outputMs.ToArray();
        }
        finally
        {
            foreach (var img in loadedImages)
                img.Dispose();
        }
    }

    private static void GenerateGifTransitionFrames(
        Image<Rgba32> animated,
        Image<Rgba32> from,
        Image<Rgba32> to,
        int width,
        int height,
        ImageTransitionType transition,
        int steps,
        int stepCentiseconds)
    {
        for (int step = 1; step <= steps; step++)
        {
            float progress = (float)step / (steps + 1);

            using var frame = new Image<Rgba32>(width, height);

            switch (transition)
            {
                case ImageTransitionType.SlideLeft:
                    BuildSlideFrame(from, to, frame, width, height, progress, leftToRight: false);
                    break;

                case ImageTransitionType.SlideRight:
                    BuildSlideFrame(from, to, frame, width, height, progress, leftToRight: true);
                    break;

                case ImageTransitionType.FlashGlow:
                    BuildFlashGlowFrame(from, to, frame, width, height, progress);
                    break;

                case ImageTransitionType.ZoomFade:
                    BuildZoomFadeFrame(from, to, frame, width, height, progress);
                    break;

                case ImageTransitionType.CrossFade:
                default:
                    BuildCrossFadeFrame(from, to, frame, width, height, progress);
                    break;
            }

            frame.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = stepCentiseconds;
            animated.Frames.AddFrame(frame.Frames.RootFrame);
        }
    }

    private static void GenerateTransitionFrames(
        Image<Rgba32> animated,
        Image<Rgba32> from,
        Image<Rgba32> to,
        int width,
        int height,
        ImageTransitionType transition,
        int steps,
        uint stepDelay)
    {
        for (int step = 1; step <= steps; step++)
        {
            float progress = (float)step / (steps + 1);

            using var frame = new Image<Rgba32>(width, height);

            switch (transition)
            {
                case ImageTransitionType.SlideLeft:
                    BuildSlideFrame(from, to, frame, width, height, progress, leftToRight: false);
                    break;

                case ImageTransitionType.SlideRight:
                    BuildSlideFrame(from, to, frame, width, height, progress, leftToRight: true);
                    break;

                case ImageTransitionType.FlashGlow:
                    BuildFlashGlowFrame(from, to, frame, width, height, progress);
                    break;

                case ImageTransitionType.ZoomFade:
                    BuildZoomFadeFrame(from, to, frame, width, height, progress);
                    break;

                case ImageTransitionType.CrossFade:
                default:
                    BuildCrossFadeFrame(from, to, frame, width, height, progress);
                    break;
            }

            frame.Frames.RootFrame.Metadata.GetWebpMetadata().FrameDelay = stepDelay;
            animated.Frames.AddFrame(frame.Frames.RootFrame);
        }
    }

    private static void BuildCrossFadeFrame(Image<Rgba32> from, Image<Rgba32> to, Image<Rgba32> target, int width, int height, float alpha)
    {
        float invAlpha = 1f - alpha;
        from.ProcessPixelRows(to, target, (fromAcc, toAcc, targetAcc) =>
        {
            for (int y = 0; y < height; y++)
            {
                var rFrom = fromAcc.GetRowSpan(y);
                var rTo = toAcc.GetRowSpan(y);
                var rTarget = targetAcc.GetRowSpan(y);

                for (int x = 0; x < width; x++)
                {
                    var p1 = rFrom[x];
                    var p2 = rTo[x];

                    byte r = (byte)(p1.R * invAlpha + p2.R * alpha);
                    byte g = (byte)(p1.G * invAlpha + p2.G * alpha);
                    byte b = (byte)(p1.B * invAlpha + p2.B * alpha);
                    byte a = (byte)(p1.A * invAlpha + p2.A * alpha);

                    rTarget[x] = new Rgba32(r, g, b, a);
                }
            }
        });
    }

    private static void BuildSlideFrame(Image<Rgba32> from, Image<Rgba32> to, Image<Rgba32> target, int width, int height, float progress, bool leftToRight)
    {
        // Smooth easing: ease-in-out
        float t = progress < 0.5f ? 2f * progress * progress : -1f + (4f - 2f * progress) * progress;
        int shift = Math.Clamp((int)Math.Round(t * width), 0, width);

        from.ProcessPixelRows(to, target, (fromAcc, toAcc, targetAcc) =>
        {
            for (int y = 0; y < height; y++)
            {
                var rFrom = fromAcc.GetRowSpan(y);
                var rTo = toAcc.GetRowSpan(y);
                var rTarget = targetAcc.GetRowSpan(y);

                for (int x = 0; x < width; x++)
                {
                    if (leftToRight)
                    {
                        // From moves to the right, To enters from the left
                        if (x < shift)
                        {
                            int toX = width - shift + x;
                            rTarget[x] = (toX >= 0 && toX < width) ? rTo[toX] : rTo[0];
                        }
                        else
                        {
                            int fromX = x - shift;
                            rTarget[x] = (fromX >= 0 && fromX < width) ? rFrom[fromX] : rFrom[width - 1];
                        }
                    }
                    else
                    {
                        // From moves to the left, To enters from the right
                        int split = width - shift;
                        if (x < split)
                        {
                            int fromX = x + shift;
                            rTarget[x] = (fromX >= 0 && fromX < width) ? rFrom[fromX] : rFrom[width - 1];
                        }
                        else
                        {
                            int toX = x - split;
                            rTarget[x] = (toX >= 0 && toX < width) ? rTo[toX] : rTo[0];
                        }
                    }
                }
            }
        });
    }

    private static void BuildFlashGlowFrame(Image<Rgba32> from, Image<Rgba32> to, Image<Rgba32> target, int width, int height, float alpha)
    {
        // Intensity peaks in the middle (white flash)
        float flash = (float)Math.Sin(alpha * Math.PI) * 0.45f;
        float invAlpha = 1f - alpha;

        from.ProcessPixelRows(to, target, (fromAcc, toAcc, targetAcc) =>
        {
            for (int y = 0; y < height; y++)
            {
                var rFrom = fromAcc.GetRowSpan(y);
                var rTo = toAcc.GetRowSpan(y);
                var rTarget = targetAcc.GetRowSpan(y);

                for (int x = 0; x < width; x++)
                {
                    var p1 = rFrom[x];
                    var p2 = rTo[x];

                    float r = (p1.R * invAlpha + p2.R * alpha) + flash * 255f;
                    float g = (p1.G * invAlpha + p2.G * alpha) + flash * 255f;
                    float b = (p1.B * invAlpha + p2.B * alpha) + flash * 255f;

                    rTarget[x] = new Rgba32(
                        (byte)Math.Clamp(r, 0, 255),
                        (byte)Math.Clamp(g, 0, 255),
                        (byte)Math.Clamp(b, 0, 255),
                        255);
                }
            }
        });
    }

    private static void BuildZoomFadeFrame(Image<Rgba32> from, Image<Rgba32> to, Image<Rgba32> target, int width, int height, float alpha)
    {
        // Zoom-in effect: scale factor from 1.0 to 1.15
        float zoom = 1.0f + (alpha * 0.12f);
        float invAlpha = 1f - alpha;

        float cx = width / 2f;
        float cy = height / 2f;

        from.ProcessPixelRows(to, target, (fromAcc, toAcc, targetAcc) =>
        {
            for (int y = 0; y < height; y++)
            {
                var rTo = toAcc.GetRowSpan(y);
                var rTarget = targetAcc.GetRowSpan(y);

                float srcY = cy + (y - cy) / zoom;
                int iy = Math.Clamp((int)Math.Round(srcY), 0, height - 1);
                var rFromZoom = fromAcc.GetRowSpan(iy);

                for (int x = 0; x < width; x++)
                {
                    float srcX = cx + (x - cx) / zoom;
                    int ix = Math.Clamp((int)Math.Round(srcX), 0, width - 1);

                    var p1 = rFromZoom[ix];
                    var p2 = rTo[x];

                    byte r = (byte)(p1.R * invAlpha + p2.R * alpha);
                    byte g = (byte)(p1.G * invAlpha + p2.G * alpha);
                    byte b = (byte)(p1.B * invAlpha + p2.B * alpha);

                    rTarget[x] = new Rgba32(r, g, b, 255);
                }
            }
        });
    }
}
