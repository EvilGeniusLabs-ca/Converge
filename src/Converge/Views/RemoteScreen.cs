using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Converge.Sessions;

namespace Converge.Views
{
    // A remote desktop's picture, drawn one picture pixel to one screen pixel (or
    // stretched, for servers that cannot resize - DesktopFit) and kept as tiles. Only the tiles a change touches are written, so only those go
    // to the graphics card again: one bitmap for the whole picture was sent whole
    // on every frame - about 33 MB for a 4K desktop, around a hundred times a
    // second - and full screen repaints lagged (2026-10-02).
    public sealed class RemoteScreen : Control
    {
        private const int TileSize = 256;

        private WriteableBitmap?[] _tiles = [];
        private int _width, _height, _columns, _rows;
        private double _scale = 1;

        // Copies the changed area of an RGBA picture into the tiles it touches; a
        // new picture size starts again with new tiles. scale is picture pixels per
        // layout unit - the screen's scaling, divided by any stretch - so the picture
        // is laid out at its pixels divided by it.
        public void Update(byte[] rgba, int width, int height, ChangedArea changed, double scale)
        {
            if (width <= 0 || height <= 0)
                return;
            if (width != _width || height != _height)
            {
                foreach (var tile in _tiles)
                    tile?.Dispose();
                (_width, _height) = (width, height);
                _columns = (width + TileSize - 1) / TileSize;
                _rows = (height + TileSize - 1) / TileSize;
                _tiles = new WriteableBitmap?[_columns * _rows];
                changed = ChangedArea.All(width, height);
            }
            if (scale != _scale)
            {
                _scale = scale;
                InvalidateVisual();
            }
            Width = width / scale;
            Height = height / scale;

            changed = changed.Within(width, height);
            if (changed.IsEmpty)
                return;
            for (var row = changed.Top / TileSize; row <= changed.Bottom / TileSize; row++)
                for (var column = changed.Left / TileSize; column <= changed.Right / TileSize; column++)
                    CopyToTile(rgba, column, row, changed);
            InvalidateVisual();
        }

        private void CopyToTile(byte[] rgba, int column, int row, ChangedArea changed)
        {
            var (x0, y0) = (column * TileSize, row * TileSize);
            var (tileWidth, tileHeight) = (Math.Min(TileSize, _width - x0), Math.Min(TileSize, _height - y0));
            ref var tile = ref _tiles[row * _columns + column];
            tile ??= new WriteableBitmap(new PixelSize(tileWidth, tileHeight), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);

            // The part of the change inside this tile
            var left = Math.Max(changed.Left, x0);
            var right = Math.Min(changed.Right, x0 + tileWidth - 1);
            var top = Math.Max(changed.Top, y0);
            var bottom = Math.Min(changed.Bottom, y0 + tileHeight - 1);
            var bytes = (right - left + 1) * 4;

            using var buffer = tile.Lock();
            for (var y = top; y <= bottom; y++)
                Marshal.Copy(rgba, (y * _width + left) * 4, buffer.Address + (y - y0) * buffer.RowBytes + (left - x0) * 4, bytes);
        }

        // A point on the picture, in layout units, as a picture pixel
        public (int X, int Y) ToPixel(Point point) => ((int)(point.X * _scale), (int)(point.Y * _scale));

        // Each tile's edges are snapped to whole screen pixels, shared with its
        // neighbours: stretched by anything but a whole number, edges fell between
        // screen pixels and showed as thin lines between the tiles (2026-10-05)
        public override void Render(DrawingContext context)
        {
            var screen = (VisualRoot as TopLevel)?.RenderScaling ?? 1;
            var perPixel = screen / _scale;
            double Edge(int pixel) => Math.Round(pixel * perPixel) / screen;

            for (var row = 0; row < _rows; row++)
                for (var column = 0; column < _columns; column++)
                {
                    if (_tiles[row * _columns + column] is not { } tile)
                        continue;
                    var size = tile.PixelSize;
                    var (x, y) = (column * TileSize, row * TileSize);
                    var left = Edge(x);
                    var top = Edge(y);
                    context.DrawImage(tile, new Rect(0, 0, size.Width, size.Height),
                        new Rect(left, top, Edge(x + size.Width) - left, Edge(y + size.Height) - top));
                }
        }
    }
}
