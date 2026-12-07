using static Winmangrus.Native;

namespace Winmangrus;

/// <summary>Tray icons that show the current virtual desktop number.</summary>
static unsafe class DesktopIcon
{
    const uint BADGE_COLOR = 0xFF1D6FE0; // BGRA pixel of #1d6fe0, opaque

    /// <summary>resources/N.ico (embedded as digitN.ico) scaled to size; 0 if there is none for n.</summary>
    public static nint Digit(int n, int size)
    {
        using var s = typeof(DesktopIcon).Assembly.GetManifestResourceStream($"digit{n}.ico");
        if (s == null) return 0;
        var b = new byte[s.Length];
        s.ReadExactly(b);
        int length = BitConverter.ToInt32(b, 14), offset = BitConverter.ToInt32(b, 18); // first ICONDIRENTRY
        fixed (byte* p = b) return CreateIconFromResourceEx(p + offset, (uint)length, 1, 0x00030000, size, size, 0);
    }

    /// <summary>The app icon with n in white on a blue rounded square in the bottom-right corner.</summary>
    public static nint Badge(nint appIcon, int size, int n)
    {
        var bmi = new BITMAPINFOHEADER { Size = 40, Width = size, Height = -size /* top-down */, Planes = 1, BitCount = 32 };
        nint dc = CreateCompatibleDC(0);
        uint* px;
        nint dib = CreateDIBSection(dc, &bmi, 0, (void**)&px, 0, 0);
        ICONINFO ii;
        if (GetIconInfo(appIcon, &ii) != 0)
        {
            GetDIBits(dc, ii.Color, 0, (uint)size, px, &bmi, 0);
            DeleteObject(ii.Color);
            DeleteObject(ii.Mask);
        }

        int side = BadgeSide(size), x0 = size - side, radius = Math.Max(2, side / 4);
        for (int y = x0; y < size; y++)
            for (int x = x0; x < size; x++)
                if (InRoundedSquare(x - x0, y - x0, side, radius)) px[y * size + x] = BADGE_COLOR;

        var oldBitmap = SelectObject(dc, dib);
        var lf = new LOGFONTW { Height = -(int)(side * (n > 9 ? 0.8 : 1.05)), Weight = 700, Quality = 4 /* ANTIALIASED_QUALITY */ };
        "Segoe UI".CopyTo(new Span<char>(lf.FaceName, 32));
        nint font = CreateFontIndirectW(&lf), oldFont = SelectObject(dc, font);
        SetBkMode(dc, 1 /* TRANSPARENT */);
        SetTextColor(dc, 0xFFFFFF);
        var rc = new RECT { Left = x0, Top = x0, Right = size, Bottom = size };
        DrawTextW(dc, n.ToString(), -1, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        GdiFlush();
        // GDI text writes alpha 0: make the badge opaque again.
        for (int y = x0; y < size; y++)
            for (int x = x0; x < size; x++)
                if (InRoundedSquare(x - x0, y - x0, side, radius)) px[y * size + x] |= 0xFF000000;
        SelectObject(dc, oldFont);
        DeleteObject(font);
        SelectObject(dc, oldBitmap);
        DeleteDC(dc);

        nint mask = CreateBitmap(size, size, 1, 1, null); // ignored: the 32-bit color bitmap carries alpha
        var info = new ICONINFO { IsIcon = 1, Mask = mask, Color = dib };
        var icon = CreateIconIndirect(&info);
        DeleteObject(mask);
        DeleteObject(dib);
        return icon;
    }

    internal static int BadgeSide(int size) => (int)Math.Round(size * 0.625);

    /// <summary>Whether pixel (x, y) lies in a side x side square whose corners are rounded with the given radius.</summary>
    internal static bool InRoundedSquare(int x, int y, int side, int radius)
    {
        int dx = Math.Max(0, Math.Max(radius - x, x - (side - 1 - radius)));
        int dy = Math.Max(0, Math.Max(radius - y, y - (side - 1 - radius)));
        return x >= 0 && y >= 0 && x < side && y < side && dx * dx + dy * dy <= radius * radius;
    }
}
