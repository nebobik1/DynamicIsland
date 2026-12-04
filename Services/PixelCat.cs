using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

/// <summary>
/// High-detail 32x24 pixel-art orange tabby cat. Paws rest right at the bottom edge (row 22) for exact placement.
/// </summary>
public static class PixelCat
{
    private static readonly string[] FrameWalk1 =
    [
        "................................",
        "................................",
        "................................",
        "..................KK.....KK.....",
        ".................KPKK...KKPK....",
        ".................KPPKK.KKPPK....",
        ".................KOOKKKKKOOK....",
        "................KOOODDHDOOOOK...",
        "................KOHHOOOOOOHOK...",
        "................KOOOEWOOOEWOK...",
        "...KK...........KOOLLLLLLPPPK...",
        "..KOOK...........KOOLLLLLLOK....",
        "..KODK......KKKKKKOOOOOOOOK.....",
        "..KOOK..KKKKOOOODDOODDOOOOK.....",
        "...KOOKKOOOOOOODDOODDOOLLOOK....",
        "...KOOOOOOOOOOOOOOOHOOOLLLOOK...",
        "....KOOOOOODDOOOOOOOOLLLLLLK....",
        "....KOOOOOOLLOOOOOOOOLLLLOK.....",
        ".....KOOOKKLLLLLLLLLLKOOOK......",
        "....KOOOK..KKKKKKKKKK.KOOOK.....",
        "....KSSK...............KSSK.....",
        "...KLLKK...............KLLKK....",
        "...KKKK.................KKKK....",
        "................................"
    ];

    private static readonly string[] FrameWalk2 =
    [
        "................................",
        "................................",
        "................................",
        "..................KK.....KK.....",
        ".................KPKK...KKPK....",
        ".................KPPKK.KKPPK....",
        ".................KOOKKKKKOOK....",
        "................KOOODDHDOOOOK...",
        "................KOHHOOOOOOHOK...",
        "..KK............KOOOEWOOOEWOK...",
        ".KOOK...........KOOLLLLLLPPPK...",
        ".KODK............KOOLLLLLLOK....",
        "..KOOK......KKKKKKOOOOOOOOK.....",
        "..KOOK..KKKKOOOODDOODDOOOOK.....",
        "...KOOKKOOOOOOODDOODDOOLLOOK....",
        "...KOOOOOOOOOOOOOOOHOOOLLLOOK...",
        "....KOOOOOODDOOOOOOOOLLLLLLK....",
        "....KOOOOOOLLOOOOOOOOLLLLOK.....",
        ".....KOOOKKLLLLLLLLLLKOOOK......",
        ".....KOOOK.KKKKKKKKKKKOOOK......",
        "......KSSK...........KSSK.......",
        "......KLLKK..........KLLKK......",
        "......KKKK...........KKKK.......",
        "................................"
    ];

    private static readonly string[] FrameWalk3 =
    [
        "................................",
        "................................",
        "................................",
        "..................KK.....KK.....",
        ".................KPKK...KKPK....",
        ".................KPPKK.KKPPK....",
        ".................KOOKKKKKOOK....",
        "................KOOODDHDOOOOK...",
        "................KOHHOOOOOOHOK...",
        "................KOOOEWOOOEWOK...",
        ".KK.............KOOLLLLLLPPPK...",
        "KOOK.............KOOLLLLLLOK....",
        "KODK........KKKKKKOOOOOOOOK.....",
        ".KOOK...KKKKOOOODDOODDOOOOK.....",
        "..KOOKKKOOOOOOODDOODDOOLLOOK....",
        "...KOOOOOOOOOOOOOOOHOOOLLLOOK...",
        "....KOOOOOODDOOOOOOOOLLLLLLK....",
        "....KOOOOOOLLOOOOOOOOLLLLOK.....",
        ".....KOOOKKLLLLLLLLLLKOOOK......",
        "......KOOOKKKKKKKKKKOOOK........",
        ".......KSSK........KSSK.........",
        ".......KLLKK......KLLKK.........",
        ".......KKKK.......KKKK..........",
        "................................"
    ];

    private static readonly string[] FrameSit =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        ".................KK.....KK......",
        "................KPKK...KKPK.....",
        "................KPPKK.KKPPK.....",
        "................KOOKKKKKOOK.....",
        "...............KOOODDHDOOOOK....",
        "...............KOHHOOOOOOHOK....",
        "...............KOOOEWOOOEWOK....",
        "...............KOOLLLLLLPPPK....",
        "................KOOLLLLLLOK.....",
        "...............KOOOOOOOOOOK.....",
        "..............KOOODDOOLLOOK.....",
        ".............KOOOODDOOLLLOOK....",
        "...KK.......KOOOOOOOLLLLLOOK....",
        "..KOOK.....KOOOOOOOLLLLLLOK.....",
        "..KODK....KOOOOOOOKLLLLLLK......",
        "...KOOK..KOOOOOOOKKLLLLOK.......",
        "...KOOOKKOOOOOOOK.KLLKKLLK......",
        "....KOOOOOOOOOOK..KLLKKLLK......",
        ".....KKKKKKKKKK....KKKKKK.......",
        "................................"
    ];

    private static readonly string[] FrameSitBlink =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        ".................KK.....KK......",
        "................KPKK...KKPK.....",
        "................KPPKK.KKPPK.....",
        "................KOOKKKKKOOK.....",
        "...............KOOODDHDOOOOK....",
        "...............KOHHOOOOOOHOK....",
        "...............KOOOKKOOOKKOK....",
        "...............KOOLLLLLLPPPK....",
        "................KOOLLLLLLOK.....",
        "...............KOOOOOOOOOOK.....",
        "..............KOOODDOOLLOOK.....",
        ".............KOOOODDOOLLLOOK....",
        "...KK.......KOOOOOOOLLLLLOOK....",
        "..KOOK.....KOOOOOOOLLLLLLOK.....",
        "..KODK....KOOOOOOOKLLLLLLK......",
        "...KOOK..KOOOOOOOKKLLLLOK.......",
        "...KOOOKKOOOOOOOK.KLLKKLLK......",
        "....KOOOOOOOOOOK..KLLKKLLK......",
        ".....KKKKKKKKKK....KKKKKK.......",
        "................................"
    ];

    private static readonly string[] FrameHappy =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        ".................KK.....KK......",
        "................KPKK...KKPK.....",
        "................KPPKK.KKPPK.....",
        "................KOOKKKKKOOK.....",
        "...............KOOODDHDOOOOK....",
        "...............KOHHOOOOOOHOK....",
        "...............KOOKKKOOKKKOK....",
        "...............KOOPPLLLLPPPK....",
        "................KOOLLLLLLOK.....",
        "...............KOOOOOOOOOOK.....",
        "..............KOOODDOOLLOOK.....",
        ".............KOOOODDOOLLLOOK....",
        "..KK........KOOOOOOOLLLLLOOK....",
        ".KOOK......KOOOOOOOLLLLLLOK.....",
        ".KODK.....KOOOOOOOKLLLLLLK......",
        "..KOOK...KOOOOOOOKKLLLLOK.......",
        "...KOOKKKOOOOOOOK.KLLKKLLK......",
        "....KOOOOOOOOOOK..KLLKKLLK......",
        ".....KKKKKKKKKK....KKKKKK.......",
        "................................"
    ];

    private static readonly string[] FrameStretch =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "..................KK.....KK.....",
        ".................KPKK...KKPK....",
        ".................KOOKKKKKOOK....",
        "...KK...........KOOODDOOOOOK....",
        "..KOOK..........KOOOKKOOOKKOK...",
        "..KODK..........KOOLLLLLLPPPK...",
        "...KOOK....KKKKKKOOLLLLLLOK.....",
        "...KOOKKKKOOOOODDOOOOOOOK.......",
        "....KOOOOOOOODDOOOOOOOOK........",
        ".....KOOOOOHHOOOOOOOLLOOK.......",
        "......KOOOOOODDOOOOOLLLOOK......",
        "......KOOOOOOOKKLLLLLLOK........",
        ".....KOOOK.......KKKKKK.........",
        "....KOOOK.......................",
        "...KLLKK........KKKKKK..........",
        "...KKKK........KLLLLLLK.........",
        "................KKKKKK..........",
        "................................",
        "................................"
    ];

    private static readonly string[] FrameSleep1 =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "..........KKKKKK................",
        "........KKOODDOOKKK.............",
        ".......KOOODDOOOOOOKKK..........",
        "......KOOOOHOOOODDOOOOKK........",
        ".....KOOOKK..KKOODDOOOOOK.......",
        "....KOOOK.KK.KPKKOHOOOOOK.......",
        "....KOOOKKPKKKOOOKKOOOOOK.......",
        "....KOOOOKKOOOOOKOOOOOOOK.......",
        ".....KOOOLLLLOOOKDOOOOOK........",
        "......KOOLLLLLKKKKKKKKK.........",
        ".......KKKKKKKK.................",
        "................................"
    ];

    private static readonly string[] FrameSleep2 =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "................................",
        "..........KKKKKK................",
        "........KKOODDOOKKK.............",
        ".......KOOODDOOOOOOKKK..........",
        "......KOOOOHOOOODDOOOOKK........",
        ".....KOOOHOOOOOODDOOOOOOK.......",
        "....KOOOKK..KKOODDOOOOOOK.......",
        "....KOOOK.KK.KPKKOHOOOOOK.......",
        "....KOOOKKPKKKOOOKKOOOOOK.......",
        "....KOOOOKKOOOOOKOOOOOOOK.......",
        ".....KOOOLLLLOOOKDOOOOOK........",
        "......KOOLLLLLKKKKKKKKK.........",
        ".......KKKKKKKK.................",
        "................................"
    ];

    private static readonly string[] FrameAlert =
    [
        "................................",
        "................................",
        "................................",
        "................................",
        ".................KK.....KK......",
        "................KPKK...KKPK.....",
        "................KPPKK.KKPPK.....",
        "................KOOKKKKKOOK.....",
        "...............KOOODDHDOOOOK....",
        "...............KOOOWWOOOWWOK....",
        "...............KOOOWKOOOWKOK....",
        "...............KOOLLLLLLPPPK....",
        "................KOOLLLLLLOK.....",
        "...............KOOOOOOOOOOK.....",
        "..KK..........KOOODDOOLLOOK.....",
        ".KOOK........KOOOODDOOLLLOOK....",
        ".KODK.......KOOOOOOOLLLLLOOK....",
        "..KOOK.....KOOOOOOOLLLLLLOK.....",
        "...KOOK...KOOOOOOOKLLLLLLK......",
        "....KOOOKKOOOOOOOKKLLLLOK.......",
        ".....KOOOOOOOOOOK.KLLKKLLK......",
        "......KOOOOOOOOOK.KLLKKLLK......",
        ".......KKKKKKKKK...KKKKKK.......",
        "................................"
    ];

    public static BitmapSource Walk1 { get; } = BuildFrame(FrameWalk1);
    public static BitmapSource Walk2 { get; } = BuildFrame(FrameWalk2);
    public static BitmapSource Walk3 { get; } = BuildFrame(FrameWalk3);
    public static BitmapSource Sit { get; } = BuildFrame(FrameSit);
    public static BitmapSource SitBlink { get; } = BuildFrame(FrameSitBlink);
    public static BitmapSource Happy { get; } = BuildFrame(FrameHappy);
    public static BitmapSource Stretch { get; } = BuildFrame(FrameStretch);
    public static BitmapSource Sleep1 { get; } = BuildFrame(FrameSleep1);
    public static BitmapSource Sleep2 { get; } = BuildFrame(FrameSleep2);
    public static BitmapSource Alert { get; } = BuildFrame(FrameAlert);

    private static BitmapSource BuildFrame(string[] rows)
    {
        const int w = 32;
        const int h = 24;
        byte[] pixels = new byte[w * h * 4];

        for (int y = 0; y < h; y++)
        {
            string row = rows[y];
            for (int x = 0; x < w; x++)
            {
                Color c = row[x] switch
                {
                    'K' => Color.FromArgb(255, 38, 19, 11),
                    'H' => Color.FromArgb(255, 255, 176, 87),
                    'O' => Color.FromArgb(255, 255, 133, 36),
                    'D' => Color.FromArgb(255, 201, 80, 0),
                    'S' => Color.FromArgb(255, 158, 59, 0),
                    'L' => Color.FromArgb(255, 255, 233, 204),
                    'P' => Color.FromArgb(255, 255, 135, 168),
                    'E' => Color.FromArgb(255, 52, 211, 153),
                    'W' => Color.FromArgb(255, 255, 255, 255),
                    _ => Color.FromArgb(0, 0, 0, 0)
                };

                int idx = (y * w + x) * 4;
                pixels[idx + 0] = c.B;
                pixels[idx + 1] = c.G;
                pixels[idx + 2] = c.R;
                pixels[idx + 3] = c.A;
            }
        }

        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
        wb.Freeze();
        return wb;
    }
}
