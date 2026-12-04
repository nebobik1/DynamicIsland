using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

public enum AgentActivityKind
{
    Idle,
    Working,
    Ready
}

public sealed record AgentActivityState(AgentActivityKind Kind, string Label);

/// <summary>
/// Lightweight watcher for the active Antigravity session transcript (tails only the last JSONL line).
/// </summary>
public sealed class AntigravityWatcherService
{
    private readonly string _brainRoot;
    private string? _cachedFile;
    private DateTime _lastScanUtc = DateTime.MinValue;
    private DateTime _lastFileWriteUtc = DateTime.MinValue;
    private int _lastStepIndex = -1;
    private AgentActivityKind _prevKind = AgentActivityKind.Idle;
    private DateTime _readyUntilUtc = DateTime.MinValue;

    public AgentActivityState CurrentState { get; private set; } = new(AgentActivityKind.Idle, "");

    public event Action<AgentActivityState, bool /* becameReady */>? StateChanged;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    public AntigravityWatcherService()
    {
        _brainRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "brain");
    }

    public void Poll()
    {
        var now = DateTime.UtcNow;

        // Re-scan brain directories at most every 5 seconds to pick up new conversations
        if (_cachedFile == null || (now - _lastScanUtc).TotalSeconds >= 5.0)
        {
            _lastScanUtc = now;
            _cachedFile = FindMostRecentTranscript();
        }

        if (_cachedFile == null || !File.Exists(_cachedFile))
        {
            Publish(new AgentActivityState(AgentActivityKind.Idle, ""), becameReady: false);
            return;
        }

        DateTime writeUtc;
        try { writeUtc = File.GetLastWriteTimeUtc(_cachedFile); }
        catch { return; }

        if (writeUtc != _lastFileWriteUtc)
        {
            _lastFileWriteUtc = writeUtc;
            var parsed = ParseLastLine(_cachedFile, writeUtc, now);
            bool becameReady = parsed.Kind == AgentActivityKind.Ready && _prevKind == AgentActivityKind.Working;
            if (becameReady)
                _readyUntilUtc = now.AddSeconds(10);

            _prevKind = parsed.Kind;
            Publish(parsed, becameReady);
            return;
        }

        // Expire Ready or stale Working state
        if (CurrentState.Kind == AgentActivityKind.Ready && now >= _readyUntilUtc)
        {
            _prevKind = AgentActivityKind.Idle;
            Publish(new AgentActivityState(AgentActivityKind.Idle, ""), becameReady: false);
        }
        else if (CurrentState.Kind == AgentActivityKind.Working && (now - writeUtc).TotalSeconds > 90)
        {
            _prevKind = AgentActivityKind.Idle;
            Publish(new AgentActivityState(AgentActivityKind.Idle, ""), becameReady: false);
        }
    }

    private void Publish(AgentActivityState next, bool becameReady)
    {
        if (next == CurrentState && !becameReady) return;
        CurrentState = next;
        StateChanged?.Invoke(next, becameReady);
    }

    private string? FindMostRecentTranscript()
    {
        try
        {
            if (!Directory.Exists(_brainRoot)) return null;
            string? bestFile = null;
            DateTime bestTime = DateTime.MinValue;

            foreach (string convDir in Directory.EnumerateDirectories(_brainRoot))
            {
                string logPath = Path.Combine(convDir, ".system_generated", "logs", "transcript.jsonl");
                if (!File.Exists(logPath)) continue;
                DateTime t = File.GetLastWriteTimeUtc(logPath);
                if (t > bestTime)
                {
                    bestTime = t;
                    bestFile = logPath;
                }
            }
            return bestFile;
        }
        catch
        {
            return null;
        }
    }

    private AgentActivityState ParseLastLine(string path, DateTime writeUtc, DateTime now)
    {
        try
        {
            string? lastLine = ReadLastNonEmptyLine(path);
            if (string.IsNullOrWhiteSpace(lastLine))
                return new(AgentActivityKind.Idle, "");

            using var doc = JsonDocument.Parse(lastLine);
            var root = doc.RootElement;

            int stepIdx = root.TryGetProperty("step_index", out var si) && si.TryGetInt32(out int idx) ? idx : -1;
            string source = root.TryGetProperty("source", out var src) ? (src.GetString() ?? "") : "";
            string type = root.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "") : "";
            string status = root.TryGetProperty("status", out var st) ? (st.GetString() ?? "") : "";

            bool hasTools = root.TryGetProperty("tool_calls", out var tc)
                            && tc.ValueKind == JsonValueKind.Array
                            && tc.GetArrayLength() > 0;

            bool isRecent = (now - writeUtc).TotalSeconds <= 45;

            if (type == "PLANNER_RESPONSE" && status == "DONE" && !hasTools)
            {
                if (_lastStepIndex != -1 && stepIdx != _lastStepIndex && isRecent)
                {
                    _lastStepIndex = stepIdx;
                    return new(AgentActivityKind.Ready, "Antigravity готов");
                }
                _lastStepIndex = stepIdx;
                return CurrentState.Kind == AgentActivityKind.Ready && now < _readyUntilUtc
                    ? CurrentState
                    : new(AgentActivityKind.Idle, "");
            }

            _lastStepIndex = stepIdx;
            if (!isRecent)
                return new(AgentActivityKind.Idle, "");

            if (hasTools)
            {
                string toolName = "";
                var firstTool = tc[0];
                if (firstTool.TryGetProperty("name", out var nm))
                    toolName = nm.GetString() ?? "";
                else if (firstTool.TryGetProperty("tool_name", out var tnm))
                    toolName = tnm.GetString() ?? "";

                return new(AgentActivityKind.Working, MapToolLabel(toolName));
            }

            if (source == "USER_EXPLICIT" || type == "USER_INPUT")
                return new(AgentActivityKind.Working, "Думает…");

            return new(AgentActivityKind.Working, "Работает…");
        }
        catch
        {
            return CurrentState;
        }
    }

    private static string MapToolLabel(string toolName)
    {
        return toolName switch
        {
            "run_command" => "Команда…",
            "read_file" or "view_file" or "grep_search" or "find_by_name" => "Читает код…",
            "write_file" or "edit_file" or "replace_file_content" or "multi_replace_file_content" => "Правит код…",
            "search_web" => "Поиск…",
            "invoke_subagent" => "Субагент…",
            _ => "Работает…"
        };
    }

    private static string? ReadLastNonEmptyLine(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length == 0) return null;

        // Read up to last 64 KB
        long readSize = Math.Min(fs.Length, 65536);
        fs.Seek(-readSize, SeekOrigin.End);
        byte[] buf = new byte[readSize];
        int read = fs.Read(buf, 0, buf.Length);
        string chunk = Encoding.UTF8.GetString(buf, 0, read);

        string[] lines = chunk.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            if (line.StartsWith('{') && line.EndsWith('}'))
                return line;
        }
        return null;
    }

    public static void FocusAntigravityWindow()
    {
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                if (proc.MainWindowHandle == nint.Zero) continue;
                bool match = proc.ProcessName.Contains("antigravity", StringComparison.OrdinalIgnoreCase)
                             || proc.MainWindowTitle.Contains("Antigravity", StringComparison.OrdinalIgnoreCase);
                if (!match) continue;

                if (IsIconic(proc.MainWindowHandle))
                    ShowWindow(proc.MainWindowHandle, 9 /* SW_RESTORE */);
                SetForegroundWindow(proc.MainWindowHandle);
                return;
            }
        }
        catch { }
    }
}
