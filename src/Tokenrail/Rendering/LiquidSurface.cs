using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Tokenrail.Rendering;

/// <summary>
/// Where the sidebar's shapes are this frame, in DIPs. "U" runs inward from the docked screen
/// edge, so the same numbers work for a sidebar on the left or the right.
/// </summary>
public struct LiquidShape
{
    public double PillTop, PillBottom, PillWidth, PillRadius;
    public bool HasCard;
    public double CardU0, CardU1, CardTop, CardBottom, CardRadius;
    /// <summary>A near-invisible strip along the edge that still catches the mouse while tucked.</summary>
    public double HotTop, HotBottom;
}

/// <summary>What the shape is made of: its colour and opacity, the grey its rim leans to, its shadow.</summary>
public readonly record struct SurfaceLook(double R, double G, double B, double A, double Rim, double RimStrength, double Shadow)
{
    /// <summary>Deep graphite glass with a faint light rim.</summary>
    public static readonly SurfaceLook Dark = new(17, 19, 24, 0.965, 255, 0.13, 0.30);
    /// <summary>Paper white with a faint dark rim, so it still has an outline on a white page.</summary>
    public static readonly SurfaceLook Light = new(250, 251, 253, 0.975, 0, 0.17, 0.22);
}

/// <summary>
/// Draws the pill, the card and the curves that join them (and the pill to the screen edge) as
/// one liquid shape. Each part is a signed distance field; joining the fields with a rounded
/// union gives the smooth concave necks for free, in every position, and the same distances give
/// anti-aliased edges, a rim light and a soft shadow. Runs only while something moves.
/// </summary>
public sealed class LiquidSurface
{
    /// <summary>Takes effect at the next <see cref="Render"/>.</summary>
    public SurfaceLook Look { get; set; } = SurfaceLook.Dark;

    public const double NeckRadius = 16;   // card to pill join
    public const double FlareRadius = 13;  // pill to screen edge join
    public const double ShadowSize = 10;

    private int[] _buffer = [];
    private int _width, _height;
    private double _scale = 1;
    private Int32Rect _lastDirty = Int32Rect.Empty;

    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>(Re)creates the bitmap for a window of the given DIP size at the given DPI scale.</summary>
    public bool EnsureSize(double widthDip, double heightDip, double scale)
    {
        var w = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var h = Math.Max(1, (int)Math.Ceiling(heightDip * scale));
        if (Bitmap is not null && w == _width && h == _height && Math.Abs(scale - _scale) < 0.001) return false;
        _width = w;
        _height = h;
        _scale = scale;
        _buffer = new int[w * h];
        Bitmap = new WriteableBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null);
        _lastDirty = Int32Rect.Empty;
        return true;
    }

    public void Render(in LiquidShape shape, bool rightEdge)
    {
        if (Bitmap is null) return;
        var s = _scale;

        // Shape geometry in device pixels.
        var pillU1 = shape.PillWidth * s;
        var pillU0 = -40 * s;                 // runs past the edge so its edge-side corners never show
        var pillCx = (pillU0 + pillU1) / 2;
        var pillHx = (pillU1 - pillU0) / 2;
        var pillCy = (shape.PillTop + shape.PillBottom) / 2 * s;
        var pillHy = Math.Max(0.5, (shape.PillBottom - shape.PillTop) / 2 * s);
        var pillR = Math.Min(shape.PillRadius * s, Math.Min(pillHx, pillHy));

        var hasCard = shape.HasCard && shape.CardU1 > shape.CardU0 + 0.5 && shape.CardBottom > shape.CardTop + 0.5;
        var cardCx = (shape.CardU0 + shape.CardU1) / 2 * s;
        var cardHx = Math.Max(0.5, (shape.CardU1 - shape.CardU0) / 2 * s);
        var cardCy = (shape.CardTop + shape.CardBottom) / 2 * s;
        var cardHy = Math.Max(0.5, (shape.CardBottom - shape.CardTop) / 2 * s);
        var cardR = Math.Min(shape.CardRadius * s, Math.Min(cardHx, cardHy));

        var neck = NeckRadius * s;
        var flare = FlareRadius * s;
        var shadow = ShadowSize * s;
        var rim = 1.6 * s;
        var hotW = 2 * s;
        var hotTop = shape.HotTop * s;
        var hotBottom = shape.HotBottom * s;

        // Only touch the pixels that can change: this frame's shapes plus last frame's.
        var margin = shadow + flare + neck + 2;
        var uMax = Math.Max(pillU1, hasCard ? cardCx + cardHx : 0) + margin;
        var yMin = pillCy - pillHy - margin;
        var yMax = pillCy + pillHy + margin;
        if (hasCard)
        {
            yMin = Math.Min(yMin, cardCy - cardHy - margin);
            yMax = Math.Max(yMax, cardCy + cardHy + margin);
        }
        if (hotBottom > hotTop)
        {
            yMin = Math.Min(yMin, hotTop);
            yMax = Math.Max(yMax, hotBottom);
        }
        var uSpan = Math.Clamp((int)Math.Ceiling(uMax), 0, _width);
        var x0 = rightEdge ? _width - uSpan : 0;
        var dirty = Clip(new Int32Rect(x0, (int)Math.Floor(yMin), uSpan, (int)Math.Ceiling(yMax - Math.Floor(yMin))));
        var area = Union(dirty, _lastDirty);
        _lastDirty = dirty;
        if (area.IsEmpty || area.Width == 0 || area.Height == 0) return;

        var width = _width;
        var buffer = _buffer;
        var (fillR, fillG, fillB, fillA, rimGrey, rimStrength, shadowAlpha) = Look;
        Parallel.For(area.Y, area.Y + area.Height, y =>
        {
            var py = y + 0.5;
            var row = y * width;
            var pdy = Math.Abs(py - pillCy) - pillHy + pillR;
            var cdy = Math.Abs(py - cardCy) - cardHy + cardR;
            var inHot = py >= hotTop && py <= hotBottom;
            for (var x = area.X; x < area.X + area.Width; x++)
            {
                var u = rightEdge ? width - x - 0.5 : x + 0.5;

                var d = RoundBox(Math.Abs(u - pillCx) - pillHx + pillR, pdy, pillR);
                if (hasCard) d = UnionRound(d, RoundBox(Math.Abs(u - cardCx) - cardHx + cardR, cdy, cardR), neck);
                var shapes = d;
                d = UnionRound(u, d, flare); // join to the screen edge

                var cover = Math.Clamp(0.5 - d, 0, 1);
                double a, r, g, b;
                if (cover > 0)
                {
                    // Rim light just inside the outline.
                    var rimT = d > -rim ? (1 - Math.Clamp(-d / rim, 0, 1)) * rimStrength : 0;
                    var fr = fillR + (rimGrey - fillR) * rimT;
                    var fg = fillG + (rimGrey - fillG) * rimT;
                    var fb = fillB + (rimGrey - fillB) * rimT;
                    var sh = shapes > 0 && shapes < shadow ? shadowAlpha * Sq(1 - shapes / shadow) : 0;
                    a = cover * fillA + (1 - cover) * sh;
                    r = cover * fillA * fr;
                    g = cover * fillA * fg;
                    b = cover * fillA * fb;
                }
                else
                {
                    a = shapes > 0 && shapes < shadow && u > 1 ? shadowAlpha * Sq(1 - shapes / shadow) : 0;
                    r = g = b = 0;
                }
                if (inHot && u < hotW && a < 1.5 / 255) a = 1.5 / 255;
                buffer[row + x] = ((int)(a * 255 + 0.5) << 24) | ((int)(r + 0.5) << 16) | ((int)(g + 0.5) << 8) | (int)(b + 0.5);
            }
        });

        var bmp = Bitmap;
        bmp.Lock();
        try
        {
            var stride = bmp.BackBufferStride;
            for (var y = area.Y; y < area.Y + area.Height; y++)
                Marshal.Copy(buffer, y * width + area.X, bmp.BackBuffer + y * stride + area.X * 4, area.Width);
            bmp.AddDirtyRect(area);
        }
        finally
        {
            bmp.Unlock();
        }
    }

    /// <summary>Signed distance to a rounded box, given |p| - halfSize + radius per axis.</summary>
    private static double RoundBox(double qx, double qy, double r)
    {
        var ox = Math.Max(qx, 0);
        var oy = Math.Max(qy, 0);
        return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - r;
    }

    /// <summary>Union with a circular fillet of radius r where the two shapes meet.</summary>
    private static double UnionRound(double a, double b, double r)
    {
        var ux = Math.Max(r - a, 0);
        var uy = Math.Max(r - b, 0);
        return Math.Max(r, Math.Min(a, b)) - Math.Sqrt(ux * ux + uy * uy);
    }

    private static double Sq(double v) => v * v;

    private Int32Rect Clip(Int32Rect r)
    {
        var x0 = Math.Clamp(r.X, 0, _width);
        var y0 = Math.Clamp(r.Y, 0, _height);
        var x1 = Math.Clamp(r.X + r.Width, 0, _width);
        var y1 = Math.Clamp(r.Y + r.Height, 0, _height);
        return new Int32Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    private static Int32Rect Union(Int32Rect a, Int32Rect b)
    {
        if (a.IsEmpty || a.Width == 0 || a.Height == 0) return b;
        if (b.IsEmpty || b.Width == 0 || b.Height == 0) return a;
        var x0 = Math.Min(a.X, b.X);
        var y0 = Math.Min(a.Y, b.Y);
        var x1 = Math.Max(a.X + a.Width, b.X + b.Width);
        var y1 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
    }
}
