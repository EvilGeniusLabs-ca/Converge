using System.Buffers.Binary;
using Converge.Sessions;
using SkiaSharp;

namespace Converge.Tests;

// Images between the local clipboard (PNG) and RDP's (Windows bitmap, CF_DIB).
public sealed class RdpClipboardImageTests
{
    // A 3x2 PNG: top row red, green, blue; bottom row white, black, half-transparent grey
    private static byte[] SamplePng()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(3, 2, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        bitmap.SetPixel(0, 0, new SKColor(255, 0, 0));
        bitmap.SetPixel(1, 0, new SKColor(0, 255, 0));
        bitmap.SetPixel(2, 0, new SKColor(0, 0, 255));
        bitmap.SetPixel(0, 1, new SKColor(255, 255, 255));
        bitmap.SetPixel(1, 1, new SKColor(0, 0, 0));
        bitmap.SetPixel(2, 1, new SKColor(128, 128, 128, 128));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKColor Pixel(byte[] png, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(png);
        return bitmap.GetPixel(x, y);
    }

    // A bottom-up DIB of the given rows (top first), each pixel as bytes in the file's order
    private static byte[] Dib(int bits, params byte[][] rowsTopFirst)
    {
        var bytesPerPixel = bits / 8;
        var width = rowsTopFirst[0].Length / bytesPerPixel;
        var stride = (width * bytesPerPixel + 3) & ~3;
        var dib = new byte[40 + stride * rowsTopFirst.Length];
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(0), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), rowsTopFirst.Length);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), (short)bits);
        for (var y = 0; y < rowsTopFirst.Length; y++)
            rowsTopFirst[y].CopyTo(dib, 40 + (rowsTopFirst.Length - 1 - y) * stride);
        return dib;
    }

    [Fact]
    public void A_png_survives_the_trip_through_a_windows_bitmap()
    {
        var png = SamplePng();

        var back = RdpClipboardImage.DibToPng(RdpClipboardImage.PngToDib(png)!)!;

        Assert.Equal(new SKColor(255, 0, 0), Pixel(back, 0, 0));
        Assert.Equal(new SKColor(0, 0, 255), Pixel(back, 2, 0));
        Assert.Equal(new SKColor(255, 255, 255), Pixel(back, 0, 1));
        Assert.Equal(128, Pixel(back, 2, 1).Alpha);
    }

    [Fact]
    public void The_windows_bitmap_is_32_bit_and_bottom_up()
    {
        var dib = RdpClipboardImage.PngToDib(SamplePng())!;

        Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(dib));
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)));
        Assert.Equal(32, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14)));
        // The first stored row is the bottom one: white first (B, G, R, A)
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, dib[40..44]);
    }

    [Fact]
    public void A_32_bit_bitmap_with_no_alpha_at_all_is_opaque()
    {
        var dib = Dib(32, [0, 0, 255, 0, 0, 255, 0, 0]); // red, green (B, G, R, A=0)

        var png = RdpClipboardImage.DibToPng(dib)!;

        Assert.Equal(new SKColor(255, 0, 0), Pixel(png, 0, 0));
        Assert.Equal(new SKColor(0, 255, 0), Pixel(png, 1, 0));
    }

    [Fact]
    public void A_24_bit_bitmap_with_padded_rows_reads_right_way_up()
    {
        var dib = Dib(24, [0, 0, 255], [255, 0, 0]); // top red, bottom blue; rows padded to 4 bytes

        var png = RdpClipboardImage.DibToPng(dib)!;

        Assert.Equal(new SKColor(255, 0, 0), Pixel(png, 0, 0));
        Assert.Equal(new SKColor(0, 0, 255), Pixel(png, 0, 1));
    }

    [Fact]
    public void Nonsense_is_not_an_image()
    {
        Assert.Null(RdpClipboardImage.DibToPng([1, 2, 3]));
        Assert.Null(RdpClipboardImage.PngToDib([1, 2, 3]));
    }

    [Fact]
    public void Clipboard_content_with_the_same_text_and_image_matches()
    {
        var png = SamplePng();

        Assert.Equal(new ClipboardContent("a", png).Key, new ClipboardContent("a", [.. png]).Key);
        Assert.NotEqual(new ClipboardContent("a", png).Key, new ClipboardContent("a").Key);
        Assert.True(new ClipboardContent("", []).IsEmpty);
    }
}
