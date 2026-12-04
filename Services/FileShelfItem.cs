using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public sealed class FileShelfItem : INotifyPropertyChanged
{
    private static readonly Brush NormalBg = CreateBrush(19, 255, 255, 255);
    private static readonly Brush SelectedBg = CreateBrush(34, 10, 132, 255);
    private static readonly Brush DraggingBg = CreateBrush(44, 48, 209, 88);
    private static readonly Brush NormalBorder = CreateBrush(24, 255, 255, 255);
    private static readonly Brush SelectedBorder = CreateBrush(160, 10, 132, 255);
    private static readonly Brush DraggingBorder = CreateBrush(210, 48, 209, 88);

    private bool _isSelected;
    private bool _isDragging;

    public string FullPath { get; }
    public string FileName { get; }
    public string MetaText { get; }
    public string TypeBadge { get; }
    public bool IsDirectory { get; }
    public ImageSource? Icon { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            NotifyVisuals();
        }
    }

    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging == value) return;
            _isDragging = value;
            NotifyVisuals();
        }
    }

    public Brush CardBackground => _isDragging ? DraggingBg : _isSelected ? SelectedBg : NormalBg;
    public Brush CardBorderBrush => _isDragging ? DraggingBorder : _isSelected ? SelectedBorder : NormalBorder;
    public Brush CheckFill => _isSelected ? SelectedBorder : Brushes.Transparent;
    public Visibility CheckDotVisibility => _isSelected ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public FileShelfItem(string path)
    {
        FullPath = path;
        IsDirectory = Directory.Exists(path);
        FileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(FileName))
            FileName = path;

        TypeBadge = IsDirectory ? "DIR" : (Path.GetExtension(path).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext : "FILE");
        MetaText = IsDirectory ? "Папка" : FormatSize(path);
        Icon = ExtractShellIcon(path, IsDirectory);
    }

    private void NotifyVisuals([CallerMemberName] string? prop = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBackground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBorderBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CheckFill)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CheckDotVisibility)));
    }

    private static Brush CreateBrush(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    private static string FormatSize(string path)
    {
        try
        {
            long bytes = new FileInfo(path).Length;
            string[] units = ["Б", "КБ", "МБ", "ГБ"];
            double val = bytes;
            int idx = 0;
            while (val >= 1024 && idx < units.Length - 1)
            {
                val /= 1024;
                idx++;
            }
            return idx == 0 ? $"{bytes} Б" : $"{val:0.#} {units[idx]}";
        }
        catch
        {
            return "Файл";
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern nint SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    private static ImageSource? ExtractShellIcon(string path, bool isDir)
    {
        try
        {
            var shfi = new SHFILEINFO();
            uint attrs = isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
            nint res = SHGetFileInfo(path, attrs, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES);
            if (res == nint.Zero || shfi.hIcon == nint.Zero)
                return null;

            try
            {
                var img = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                img.Freeze();
                return img;
            }
            finally
            {
                DestroyIcon(shfi.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }
}
