using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Converge.Views
{
    // A remote pointer image (RGBA, not premultiplied) as a local pointer, enlarged
    // by scale to match the picture around it. By a whole number the pixels are
    // doubled cleanly; otherwise they are smoothed.
    public static class PointerImage
    {
        public static Cursor Make(int hotspotX, int hotspotY, int width, int height, byte[] rgba, double scale = 1.0)
        {
            // An immutable bitmap: Skia's CreateScaledBitmap refuses a WriteableBitmap
            // ("Invalid source bitmap type").
            var handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            Bitmap bitmap;
            try
            {
                bitmap = new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Unpremul, handle.AddrOfPinnedObject(),
                    new PixelSize(width, height), new Vector(96, 96), width * 4);
            }
            finally
            {
                handle.Free();
            }
            using var _ = bitmap;
            if (Math.Abs(scale - 1.0) < 0.01)
                return new Cursor(bitmap, new PixelPoint(hotspotX, hotspotY));

            var size = new PixelSize((int)Math.Round(width * scale), (int)Math.Round(height * scale));
            var interpolation = Math.Abs(scale - Math.Round(scale)) < 0.01 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
            using var scaled = bitmap.CreateScaledBitmap(size, interpolation);
            return new Cursor(scaled, new PixelPoint((int)(hotspotX * scale), (int)(hotspotY * scale)));
        }
    }
}
