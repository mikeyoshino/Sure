using SkiaSharp;

namespace Sure.Api.Development.Fixtures.Assets
{
    internal static class GenericDeviceIllustrations
    {
        public static byte[] CreatePng(int view)
        {
            if (view is < 0 or > 2)
            {
                throw new ArgumentOutOfRangeException(nameof(view));
            }

            using SKSurface surface = SKSurface.Create(new SKImageInfo(640, 640))
                ?? throw new InvalidOperationException("Could not draw a development illustration.");
            SKCanvas canvas = surface.Canvas;
            canvas.Clear(new SKColor(248, 239, 226));
            using SKPaint paint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill
            };

            paint.Color = new SKColor(237, 222, 207);
            canvas.DrawCircle(100, 115, 105, paint);
            paint.Color = new SKColor(244, 224, 219);
            canvas.DrawCircle(565, 535, 130, paint);
            paint.Color = new SKColor(225, 209, 195);
            canvas.DrawRoundRect(new SKRect(132, 83, 480, 595), 45, 45, paint);

            canvas.Save();
            if (view == 0)
            {
                canvas.RotateDegrees(-8, 320, 320);
            }
            else if (view == 1)
            {
                canvas.RotateDegrees(8, 320, 320);
            }
            else
            {
                canvas.RotateDegrees(-4, 320, 320);
            }

            paint.Color = new SKColor(50, 40, 71);
            canvas.DrawRoundRect(new SKRect(165, 65, 475, 575), 44, 44, paint);
            paint.Color = new SKColor(131, 93, 171);
            canvas.DrawRoundRect(new SKRect(176, 76, 464, 564), 34, 34, paint);
            if (view == 1)
            {
                paint.Color = new SKColor(168, 139, 191);
                canvas.DrawRoundRect(new SKRect(197, 100, 443, 540), 27, 27, paint);
                paint.Color = new SKColor(100, 76, 137);
                canvas.DrawRoundRect(new SKRect(226, 151, 414, 178), 13, 13, paint);
                canvas.DrawRoundRect(new SKRect(226, 200, 389, 227), 13, 13, paint);
                paint.Color = new SKColor(238, 215, 210);
                canvas.DrawCircle(319, 360, 65, paint);
                paint.Color = new SKColor(152, 108, 170);
                canvas.DrawCircle(319, 360, 44, paint);
            }
            else
            {
                paint.Color = new SKColor(82, 65, 123);
                canvas.DrawRoundRect(new SKRect(191, 92, 449, 548), 24, 24, paint);
                paint.Color = new SKColor(158, 122, 184);
                canvas.DrawOval(new SKRect(218, 183, 516, 480), paint);
                paint.Color = new SKColor(213, 173, 202);
                canvas.DrawOval(new SKRect(122, 294, 402, 559), paint);
                paint.Color = new SKColor(246, 215, 199);
                canvas.DrawOval(new SKRect(261, 375, 468, 531), paint);
            }

            if (view == 2)
            {
                paint.Color = new SKColor(239, 231, 219);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 5;
                canvas.DrawLine(380, 455, 427, 426, paint);
                paint.StrokeWidth = 3;
                canvas.DrawLine(388, 466, 434, 438, paint);
                canvas.DrawLine(373, 463, 409, 442, paint);
            }

            canvas.Restore();
            using SKImage image = surface.Snapshot();
            using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("Could not encode a development illustration.");
            return encoded.ToArray();
        }
    }
}
