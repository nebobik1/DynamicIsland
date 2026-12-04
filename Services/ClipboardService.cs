using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Services;

public enum ClipboardEntryKind
{
    Text,
    Image,
    Files
}

public sealed class ClipboardEntry : INotifyPropertyChanged
{
    private static readonly Brush NormalBg = CreateBrush(19, 255, 255, 255);
    private static readonly Brush SelectedBg = CreateBrush(34, 10, 132, 255);
    private static readonly Brush DraggingBg = CreateBrush(44, 48, 209, 88);
    private static readonly Brush NormalBorder = CreateBrush(24, 255, 255, 255);
    private static readonly Brush SelectedBorder = CreateBrush(160, 10, 132, 255);
    private static readonly Brush DraggingBorder = CreateBrush(210, 48, 209, 88);

    private bool _isSelected;
    private bool _isDragging;

    public ClipboardEntryKind Kind { get; }
    public bool IsImage => Kind == ClipboardEntryKind.Image;
    public bool IsFiles => Kind == ClipboardEntryKind.Files;
    public bool IsText => Kind == ClipboardEntryKind.Text;
    public bool IsDraggableFile => IsImage || IsFiles;

    public string FullText { get; }
    public string Preview { get; }
    public string MetaText { get; }
    public string TimeText { get; }
    public string? ImagePath { get; }
    public string? ImageHash { get; }
    public string[]? FilePaths { get; }
    public BitmapImage? Thumbnail { get; }

    public Visibility ImageVisibility => IsImage ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TextVisibility => IsText ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FileVisibility => IsFiles ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SelectBoxVisibility => IsDraggableFile ? Visibility.Visible : Visibility.Collapsed;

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

    public ClipboardEntry(string fullText, string preview, string timeText)
    {
        Kind = ClipboardEntryKind.Text;
        FullText = fullText;
        Preview = preview;
        MetaText = $"{fullText.Length} симв.";
        TimeText = timeText;
    }

    public ClipboardEntry(string imagePath, string imageHash, string resolutionText, string timeText, BitmapImage? thumb)
    {
        Kind = ClipboardEntryKind.Image;
        FullText = "";
        Preview = "Скриншот / Изображение";
        MetaText = resolutionText;
        TimeText = timeText;
        ImagePath = imagePath;
        ImageHash = imageHash;
        Thumbnail = thumb;
    }

    public ClipboardEntry(string[] filePaths, string timeText)
    {
        Kind = ClipboardEntryKind.Files;
        FullText = string.Join(Environment.NewLine, filePaths);
        FilePaths = filePaths;
        Preview = filePaths.Length == 1
            ? Path.GetFileName(filePaths[0])
            : $"{Path.GetFileName(filePaths[0])} и ещё {filePaths.Length - 1}";
        MetaText = filePaths.Length == 1 ? "Файл из буфера" : $"Файлов: {filePaths.Length}";
        TimeText = timeText;
    }
}

public sealed class ClipboardService : IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int MaxItems = 15;

    private readonly string _dataDir;
    private readonly string _imagesDir;
    private readonly string _textHistoryFile;
    private HwndSource? _source;
    private nint _hwnd;
    private DateTime _suppressUntil = DateTime.MinValue;

    public ObservableCollection<ClipboardEntry> Items { get; } = new();

    public event Action<ClipboardEntry>? NewEntryAdded;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(nint hwnd);

    public ClipboardService()
    {
        _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland");
        _imagesDir = Path.Combine(_dataDir, "clipboard_images");
        _textHistoryFile = Path.Combine(_dataDir, "clipboard.json");
        Directory.CreateDirectory(_imagesDir);
        LoadPersistedHistory();
    }

    public void Attach(Window window)
    {
        var helper = new WindowInteropHelper(window);
        _hwnd = helper.Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        AddClipboardFormatListener(_hwnd);
        CaptureCurrentClipboard(notify: false);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            if (DateTime.UtcNow < _suppressUntil)
                return nint.Zero;

            CaptureCurrentClipboard(notify: true);
        }
        return nint.Zero;
    }

    private void CaptureCurrentClipboard(bool notify)
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var list = Clipboard.GetFileDropList();
                var paths = list.Cast<string>().Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
                if (paths.Length > 0)
                {
                    CaptureFiles(paths, notify);
                    return;
                }
            }

            if (Clipboard.ContainsImage())
            {
                var bmpSource = Clipboard.GetImage();
                if (bmpSource != null)
                {
                    CaptureImage(bmpSource, notify);
                    return;
                }
            }

            if (!Clipboard.ContainsText()) return;
            string raw = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(raw)) return;

            string normalized = raw.Trim();
            string preview = normalized.Replace("\r\n", " ").Replace("\n", " ").Replace("\t", " ");
            if (preview.Length > 110)
                preview = preview[..110] + "…";

            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].IsText && Items[i].FullText == normalized)
                    Items.RemoveAt(i);
            }

            var entry = new ClipboardEntry(normalized, preview, DateTime.Now.ToString("HH:mm"));
            InsertEntry(entry, notify);
        }
        catch
        {
            // Clipboard can be temporarily locked by another process
        }
    }

    private void CaptureFiles(string[] paths, bool notify)
    {
        string key = string.Join("|", paths);
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            if (Items[i].IsFiles && Items[i].FilePaths != null && string.Join("|", Items[i].FilePaths!) == key)
                Items.RemoveAt(i);
        }

        var entry = new ClipboardEntry(paths, DateTime.Now.ToString("HH:mm"));
        InsertEntry(entry, notify);
    }

    private void CaptureImage(BitmapSource source, bool notify)
    {
        try
        {
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(ms);
            byte[] bytes = ms.ToArray();
            string hash = Convert.ToHexString(SHA256.HashData(bytes));

            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].IsImage && Items[i].ImageHash == hash)
                {
                    var existing = Items[i];
                    Items.RemoveAt(i);
                    Items.Insert(0, existing);
                    SavePersistedHistory();
                    return;
                }
            }

            string fileName = $"clip_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
            string filePath = Path.Combine(_imagesDir, fileName);
            File.WriteAllBytes(filePath, bytes);

            var thumb = LoadThumbnail(filePath);
            string res = $"{source.PixelWidth}×{source.PixelHeight}";
            var entry = new ClipboardEntry(filePath, hash, res, DateTime.Now.ToString("HH:mm"), thumb);
            InsertEntry(entry, notify);
        }
        catch { }
    }

    private void InsertEntry(ClipboardEntry entry, bool notify)
    {
        Items.Insert(0, entry);
        while (Items.Count > MaxItems)
        {
            var removed = Items[^1];
            Items.RemoveAt(Items.Count - 1);
            TryDeleteImageFile(removed);
        }

        SavePersistedHistory();
        if (notify)
            NewEntryAdded?.Invoke(entry);
    }

    public string[] GetDraggableFiles(bool selectedOnlyIfAny)
    {
        IEnumerable<ClipboardEntry> source = Items;
        if (selectedOnlyIfAny && Items.Any(x => x.IsDraggableFile && x.IsSelected))
            source = Items.Where(x => x.IsDraggableFile && x.IsSelected);

        var list = new List<string>();
        foreach (var item in source)
        {
            if (item.IsImage && !string.IsNullOrEmpty(item.ImagePath) && File.Exists(item.ImagePath))
                list.Add(item.ImagePath);
            else if (item.IsFiles && item.FilePaths != null)
            {
                foreach (var p in item.FilePaths)
                {
                    if (File.Exists(p) || Directory.Exists(p))
                        list.Add(p);
                }
            }
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public void CopyToClipboard(ClipboardEntry entry)
    {
        try
        {
            _suppressUntil = DateTime.UtcNow.AddMilliseconds(600);
            if (entry.IsImage && !string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
            {
                var fullBmp = new BitmapImage();
                fullBmp.BeginInit();
                fullBmp.CacheOption = BitmapCacheOption.OnLoad;
                fullBmp.UriSource = new Uri(entry.ImagePath);
                fullBmp.EndInit();
                fullBmp.Freeze();
                Clipboard.SetImage(fullBmp);
            }
            else if (entry.IsFiles && entry.FilePaths is { Length: > 0 })
            {
                var sc = new System.Collections.Specialized.StringCollection();
                sc.AddRange(entry.FilePaths);
                Clipboard.SetFileDropList(sc);
            }
            else if (entry.IsText)
            {
                Clipboard.SetText(entry.FullText);
            }
        }
        catch
        {
            _suppressUntil = DateTime.MinValue;
        }
    }

    public void CopyRawTextWithoutRecording(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            _suppressUntil = DateTime.UtcNow.AddMilliseconds(600);
            Clipboard.SetText(text);
        }
        catch
        {
            _suppressUntil = DateTime.MinValue;
        }
    }

    public void Remove(ClipboardEntry entry)
    {
        Items.Remove(entry);
        TryDeleteImageFile(entry);
        SavePersistedHistory();
    }

    public void Clear()
    {
        foreach (var item in Items)
            TryDeleteImageFile(item);
        Items.Clear();
        SavePersistedHistory();
    }

    private static BitmapImage? LoadThumbnail(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 110;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static void TryDeleteImageFile(ClipboardEntry entry)
    {
        try
        {
            if (entry.IsImage && !string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
                File.Delete(entry.ImagePath);
        }
        catch { }
    }

    private sealed record PersistedClipItem(
        ClipboardEntryKind Kind,
        string FullText,
        string Preview,
        string MetaText,
        string TimeText,
        string? ImagePath,
        string? ImageHash,
        string[]? FilePaths);

    private void SavePersistedHistory()
    {
        try
        {
            var dto = Items.Select(x => new PersistedClipItem(x.Kind, x.FullText, x.Preview, x.MetaText, x.TimeText, x.ImagePath, x.ImageHash, x.FilePaths)).ToList();
            File.WriteAllText(_textHistoryFile, JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    private void LoadPersistedHistory()
    {
        try
        {
            if (!File.Exists(_textHistoryFile)) return;
            var list = JsonSerializer.Deserialize<List<PersistedClipItem>>(File.ReadAllText(_textHistoryFile));
            if (list == null) return;

            foreach (var item in list)
            {
                if (item.Kind == ClipboardEntryKind.Image)
                {
                    if (string.IsNullOrEmpty(item.ImagePath) || !File.Exists(item.ImagePath)) continue;
                    Items.Add(new ClipboardEntry(item.ImagePath, item.ImageHash ?? "", item.MetaText, item.TimeText, LoadThumbnail(item.ImagePath)));
                }
                else if (item.Kind == ClipboardEntryKind.Files && item.FilePaths is { Length: > 0 })
                {
                    var valid = item.FilePaths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
                    if (valid.Length > 0)
                        Items.Add(new ClipboardEntry(valid, item.TimeText));
                }
                else if (item.Kind == ClipboardEntryKind.Text)
                {
                    Items.Add(new ClipboardEntry(item.FullText, item.Preview, item.TimeText));
                }
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_hwnd != nint.Zero)
        {
            RemoveClipboardFormatListener(_hwnd);
            _hwnd = nint.Zero;
        }
        _source?.RemoveHook(WndProc);
    }
}
