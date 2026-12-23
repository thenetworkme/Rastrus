using System.Runtime.InteropServices;

namespace Rastro;

/// <summary>Dibujo 2D con transparencia sobre GDI+ (incluido en Windows). Se carga solo al usar la píldora o un ícono.</summary>
sealed unsafe partial class Canvas : IDisposable
{
    const string G = "gdiplus";
    const int Premultiplied = 0xE200B;

    [StructLayout(LayoutKind.Sequential)] struct Startup { public uint version; public nint cb; public int a, b; }
    [StructLayout(LayoutKind.Sequential)] public struct RectF { public float x, y, w, h; }
    [StructLayout(LayoutKind.Sequential)] struct PointF { public float x, y; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public uint size; public int w, h; public ushort planes, bits; public uint compression, image; public int px, py; public uint used, important; }
    [StructLayout(LayoutKind.Sequential)] struct Size { public int w, h; }

    [LibraryImport(G)] private static partial int GdiplusStartup(nint* token, Startup* s, nint o);
    [LibraryImport(G)] private static partial int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, nint scan, nint* bmp);
    [LibraryImport(G)] private static partial int GdipGetImageGraphicsContext(nint img, nint* g);
    [LibraryImport(G)] private static partial int GdipDisposeImage(nint img);
    [LibraryImport(G)] private static partial int GdipDeleteGraphics(nint g);
    [LibraryImport(G)] private static partial int GdipFlush(nint g, int i);
    [LibraryImport(G)] private static partial int GdipSetSmoothingMode(nint g, int m);
    [LibraryImport(G)] private static partial int GdipSetPixelOffsetMode(nint g, int m);
    [LibraryImport(G)] private static partial int GdipSetInterpolationMode(nint g, int m);
    [LibraryImport(G)] private static partial int GdipSetTextRenderingHint(nint g, int m);
    [LibraryImport(G)] private static partial int GdipCreateSolidFill(uint c, nint* b);
    [LibraryImport(G)] private static partial int GdipDeleteBrush(nint b);
    [LibraryImport(G)] private static partial int GdipCreatePen1(uint c, float w, int unit, nint* p);
    [LibraryImport(G)] private static partial int GdipSetPenLineCap197819(nint p, int a, int b, int c);
    [LibraryImport(G)] private static partial int GdipDeletePen(nint p);
    [LibraryImport(G)] private static partial int GdipDrawLine(nint g, nint p, float a, float b, float c, float d);
    [LibraryImport(G)] private static partial int GdipFillPolygon(nint g, nint b, PointF* p, int n, int mode);
    [LibraryImport(G)] private static partial int GdipCreatePath(int mode, nint* p);
    [LibraryImport(G)] private static partial int GdipAddPathArc(nint p, float x, float y, float w, float h, float a, float s);
    [LibraryImport(G)] private static partial int GdipClosePathFigure(nint p);
    [LibraryImport(G)] private static partial int GdipFillPath(nint g, nint b, nint p);
    [LibraryImport(G)] private static partial int GdipDrawPath(nint g, nint pen, nint p);
    [LibraryImport(G)] private static partial int GdipDeletePath(nint p);
    [LibraryImport(G)] private static partial int GdipNewPrivateFontCollection(nint* c);
    [LibraryImport(G)] private static partial int GdipPrivateAddMemoryFont(nint c, byte* data, int n);
    [LibraryImport(G)] private static partial int GdipGetFontCollectionFamilyList(nint c, int n, nint* list, int* found);
    [LibraryImport(G)] private static partial int GdipCreateFont(nint family, float size, int style, int unit, nint* font);
    [LibraryImport(G)] private static partial int GdipDeleteFont(nint f);
    [LibraryImport(G)] private static partial int GdipStringFormatGetGenericTypographic(nint* f);
    [LibraryImport(G)] private static partial int GdipCloneStringFormat(nint f, nint* o);
    [LibraryImport(G)] private static partial int GdipDeleteStringFormat(nint f);
    [LibraryImport(G)] private static partial int GdipSetStringFormatFlags(nint f, int v);
    [LibraryImport(G)] private static partial int GdipSetStringFormatAlign(nint f, int v);
    [LibraryImport(G)] private static partial int GdipSetStringFormatLineAlign(nint f, int v);
    [LibraryImport(G)] private static partial int GdipSetStringFormatTrimming(nint f, int v);
    [LibraryImport(G, StringMarshalling = StringMarshalling.Utf16)] private static partial int GdipDrawString(nint g, string s, int n, nint font, RectF* r, nint f, nint brush);
    [LibraryImport(G, StringMarshalling = StringMarshalling.Utf16)] private static partial int GdipMeasureString(nint g, string s, int n, nint font, RectF* r, nint f, RectF* box, int* c, int* l);
    [LibraryImport(G, StringMarshalling = StringMarshalling.Utf16)] private static partial int GdipLoadImageFromFile(string f, nint* img);
    [LibraryImport(G, StringMarshalling = StringMarshalling.Utf16)] private static partial int GdipSaveImageToFile(nint img, string f, Guid* encoder, nint p);
    [LibraryImport(G)] private static partial int GdipDrawImageRect(nint g, nint img, float x, float y, float w, float h);

    [LibraryImport(G)] private static partial int GdipCreateLineBrush(PointF* a, PointF* b, uint from, uint to, int wrap, nint* brush);
    [LibraryImport(G)] private static partial int GdipSetLinePresetBlend(nint brush, uint* colors, float* at, int n);
    [LibraryImport(G)] private static partial int GdipCreatePen2(nint brush, float w, int unit, nint* p);
    [LibraryImport(G)] private static partial int GdipSetPenLineJoin(nint p, int join);
    [LibraryImport(G)] private static partial int GdipDrawLines(nint g, nint p, PointF* xy, int n);
    [LibraryImport(G)] private static partial int GdipDrawPolygon(nint g, nint p, PointF* xy, int n);
    [LibraryImport(G)] private static partial int GdipCreatePathGradientFromPath(nint path, nint* brush);
    [LibraryImport(G)] private static partial int GdipSetPathGradientCenterColor(nint brush, uint c);
    [LibraryImport(G)] private static partial int GdipSetPathGradientSurroundColorsWithCount(nint brush, uint* c, int* n);

    [LibraryImport("gdi32")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32")] private static partial nint CreateDIBSection(nint dc, Header* h, uint use, nint* bits, nint sec, uint off);
    [LibraryImport("gdi32")] private static partial nint SelectObject(nint dc, nint o);
    [LibraryImport("gdi32")] private static partial int DeleteObject(nint o);
    [LibraryImport("gdi32")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32")] private static partial int GdiFlush();
    [LibraryImport("user32")] private static partial int UpdateLayeredWindow(nint h, nint screen, Native.POINT* pos, Size* size, nint dc, Native.POINT* src, uint key, uint* blend, uint flags);
    [LibraryImport("user32")] private static partial int DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);
    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)] private static partial uint PrivateExtractIconsW(string file, int index, int cx, int cy, nint* icons, uint* ids, uint n, uint flags);
    [LibraryImport("user32")] private static partial int DestroyIcon(nint h);

    static nint regular, medium;
    static bool ready;

    readonly int width, height;
    readonly nint dc, dib, old, bitmap, g;
    readonly uint* pixels;

    static void Init()
    {
        if (ready) return;
        nint token;
        var s = new Startup { version = 1 };
        if (GdiplusStartup(&token, &s, 0) != 0) throw new InvalidOperationException("No se pudo iniciar GDI+");
        regular = Family("DMSans-Regular.ttf");
        medium = Family("DMSans-Medium.ttf");
        ready = true;
    }

    static nint Family(string resource)
    {
        using var r = typeof(Canvas).Assembly.GetManifestResourceStream(resource)!;
        int n = (int)r.Length, found;
        byte* data = (byte*)NativeMemory.Alloc((nuint)n); // GDI+ la usa mientras viva el proceso
        r.ReadExactly(new Span<byte>(data, n));
        nint c, f;
        GdipNewPrivateFontCollection(&c);
        GdipPrivateAddMemoryFont(c, data, n);
        GdipGetFontCollectionFamilyList(c, 1, &f, &found);
        if (found != 1) throw new InvalidOperationException("Letra no válida: " + resource);
        return f;
    }

    public Canvas(int w, int h)
    {
        Init();
        width = w;
        height = h;
        dc = CreateCompatibleDC(0);
        var head = new Header { size = 40, w = w, h = -h, planes = 1, bits = 32 };
        nint bits, b, gr;
        dib = CreateDIBSection(dc, &head, 0, &bits, 0, 0);
        old = SelectObject(dc, dib);
        pixels = (uint*)bits;
        GdipCreateBitmapFromScan0(w, h, w * 4, Premultiplied, bits, &b);
        GdipGetImageGraphicsContext(bitmap = b, &gr);
        g = gr;
        GdipSetSmoothingMode(g, 4);
        GdipSetPixelOffsetMode(g, 4);
        GdipSetInterpolationMode(g, 7);
        GdipSetTextRenderingHint(g, 4);
    }

    /// <summary>Copia de otro dibujo, para seguir encima.</summary>
    public Canvas(Canvas from) : this(from.width, from.height)
    {
        GdipFlush(from.g, 1);
        Buffer.MemoryCopy(from.pixels, pixels, width * height * 4L, width * height * 4L);
    }

    public void Round(float x, float y, float w, float h, float r, uint fill, uint border = 0, float line = 1)
    {
        if (w <= 0 || h <= 0) return;
        nint p;
        float d = Math.Min(r * 2, Math.Min(w, h));
        GdipCreatePath(0, &p);
        GdipAddPathArc(p, x, y, d, d, 180, 90);
        GdipAddPathArc(p, x + w - d, y, d, d, 270, 90);
        GdipAddPathArc(p, x + w - d, y + h - d, d, d, 0, 90);
        GdipAddPathArc(p, x, y + h - d, d, d, 90, 90);
        GdipClosePathFigure(p);
        nint b;
        GdipCreateSolidFill(fill, &b);
        GdipFillPath(g, b, p);
        GdipDeleteBrush(b);
        if (border != 0)
        {
            nint pen;
            GdipCreatePen1(border, line, 2, &pen);
            GdipDrawPath(g, pen, p);
            GdipDeletePen(pen);
        }
        GdipDeletePath(p);
    }

    public void Line(uint color, float thick, params ReadOnlySpan<float> xy)
    {
        nint pen;
        GdipCreatePen1(color, thick, 2, &pen);
        GdipSetPenLineCap197819(pen, 2, 2, 2);
        for (int i = 0; i + 3 < xy.Length; i += 2) GdipDrawLine(g, pen, xy[i], xy[i + 1], xy[i + 2], xy[i + 3]);
        GdipDeletePen(pen);
    }

    /// <summary>Línea seguida que cambia de color de izquierda a derecha: en los bordes, al 22 % y al 78 %.</summary>
    public void Ribbon(ReadOnlySpan<float> xy, float thick, ReadOnlySpan<uint> colors)
    {
        nint brush, pen;
        PointF a = new() { x = xy[0] - 1 }, b = new() { x = xy[^2] + 1 };
        float* at = stackalloc float[] { 0, .22f, .78f, 1 };
        if (GdipCreateLineBrush(&a, &b, 0, 0, 0, &brush) != 0) return;
        fixed (uint* c = colors) GdipSetLinePresetBlend(brush, c, at, 4);
        GdipCreatePen2(brush, thick, 2, &pen);
        GdipSetPenLineJoin(pen, 2);
        fixed (float* p = xy) GdipDrawLines(g, pen, (PointF*)p, xy.Length / 2);
        GdipDeletePen(pen);
        GdipDeleteBrush(brush);
    }

    /// <summary>Contorno cerrado, relleno.</summary>
    public void Blob(ReadOnlySpan<float> xy, uint fill, uint line, float thick)
    {
        nint brush, pen;
        fixed (float* p = xy)
        {
            GdipCreateSolidFill(fill, &brush);
            GdipFillPolygon(g, brush, (PointF*)p, xy.Length / 2, 0);
            GdipDeleteBrush(brush);
            GdipCreatePen1(line, thick, 2, &pen);
            GdipSetPenLineJoin(pen, 2);
            GdipDrawPolygon(g, pen, (PointF*)p, xy.Length / 2);
            GdipDeletePen(pen);
        }
    }

    /// <summary>Resplandor redondo que se apaga hacia fuera.</summary>
    public void Glow(float x, float y, float r, uint color)
    {
        nint path, brush;
        uint edge = color & 0xFFFFFF;
        int one = 1;
        GdipCreatePath(0, &path);
        GdipAddPathArc(path, x - r, y - r, r * 2, r * 2, 0, 360);
        GdipClosePathFigure(path);
        if (GdipCreatePathGradientFromPath(path, &brush) == 0)
        {
            GdipSetPathGradientCenterColor(brush, color);
            GdipSetPathGradientSurroundColorsWithCount(brush, &edge, &one);
            GdipFillPath(g, brush, path);
            GdipDeleteBrush(brush);
        }
        GdipDeletePath(path);
    }

    public void Triangle(uint color, float x1, float y1, float x2, float y2, float x3, float y3)
    {
        nint b;
        var p = stackalloc PointF[3];
        p[0] = new() { x = x1, y = y1 };
        p[1] = new() { x = x2, y = y2 };
        p[2] = new() { x = x3, y = y3 };
        GdipCreateSolidFill(color, &b);
        GdipFillPolygon(g, b, p, 3, 0);
        GdipDeleteBrush(b);
    }

    /// <summary>align: 0 izquierda, 1 centro, 2 derecha. Centra en vertical y recorta con "…".</summary>
    public void Text(string s, float x, float y, float w, float h, float size, uint color, int align = 0, bool bold = false)
    {
        nint font, brush, f = Format(align);
        var r = new RectF { x = x, y = y, w = w, h = h };
        GdipCreateFont(bold ? medium : regular, size, 0, 2, &font);
        GdipCreateSolidFill(color, &brush);
        GdipDrawString(g, s, s.Length, font, &r, f, brush);
        GdipDeleteBrush(brush);
        GdipDeleteFont(font);
        GdipDeleteStringFormat(f);
    }

    public float Measure(string s, float size, bool bold = false)
    {
        nint font, f = Format(0);
        RectF r = new() { w = 4000, h = 200 }, box;
        int c, l;
        GdipCreateFont(bold ? medium : regular, size, 0, 2, &font);
        GdipMeasureString(g, s, s.Length, font, &r, f, &box, &c, &l);
        GdipDeleteFont(font);
        GdipDeleteStringFormat(f);
        return box.w;
    }

    static nint Format(int align)
    {
        nint typographic, f;
        GdipStringFormatGetGenericTypographic(&typographic);
        GdipCloneStringFormat(typographic, &f);
        GdipSetStringFormatFlags(f, 0x1000 | 0x4000); // una línea, sin recortar trazos
        GdipSetStringFormatAlign(f, align);
        GdipSetStringFormatLineAlign(f, 1);
        GdipSetStringFormatTrimming(f, 3);
        return f;
    }

    /// <summary>Hora con dígitos de ancho fijo, para que no baile cada segundo.</summary>
    public float Digits(string s, float x, float y, float h, float size, uint color)
    {
        foreach (char c in s)
        {
            float w = size * (c == ':' ? .30f : .61f);
            Text(c.ToString(), x - size, y, w + size * 2, h, size, color, 1, true);
            x += w;
        }
        return x;
    }

    public static nint LoadImage(string file)
    {
        Init();
        nint img;
        return GdipLoadImageFromFile(file, &img) == 0 ? img : 0;
    }

    public void Image(nint img, float x, float y, float size) => GdipDrawImageRect(g, img, x, y, size, size);

    /// <summary>Pone el dibujo en una ventana con transparencia por píxel.</summary>
    public void Present(nint hwnd, int x, int y)
    {
        GdipFlush(g, 1);
        GdiFlush();
        Native.POINT pos = new() { x = x, y = y }, src = default;
        var size = new Size { w = width, h = height };
        uint blend = 0x01FF0000; // opacidad por píxel
        UpdateLayeredWindow(hwnd, 0, &pos, &size, dc, &src, 0, &blend, 2);
    }

    void Save(string file)
    {
        GdipFlush(g, 1);
        var png = new Guid("557CF406-1A04-11D3-9A73-0000F81EF32E");
        if (GdipSaveImageToFile(bitmap, file, &png, 0) != 0) throw new IOException("No se pudo guardar " + file);
    }

    /// <summary>Extrae el ícono de un .exe a PNG. Devuelve false si no tiene.</summary>
    public static bool SaveIcon(string exe, string png)
    {
        const int N = 64;
        nint icon = 0;
        uint id;
        uint n = PrivateExtractIconsW(exe, 0, N, N, &icon, &id, 1, 0);
        if (n is 0 or uint.MaxValue || icon == 0) return false;
        try
        {
            using var c = new Canvas(N, N);
            DrawIconEx(c.dc, 0, 0, icon, N, N, 0, 0, 3);
            GdiFlush();
            bool alpha = false;
            for (int i = 0; i < N * N && !alpha; i++) alpha = c.pixels[i] >> 24 != 0;
            if (!alpha) for (int i = 0; i < N * N; i++) c.pixels[i] |= 0xFF000000; // íconos antiguos, sin transparencia
            string temp = $"{png}.{Environment.ProcessId}";
            c.Save(temp);
            File.Move(temp, png, true);
            return true;
        }
        finally { DestroyIcon(icon); }
    }

    public void Dispose()
    {
        GdipDeleteGraphics(g);
        GdipDisposeImage(bitmap);
        SelectObject(dc, old);
        DeleteObject(dib);
        DeleteDC(dc);
    }
}
