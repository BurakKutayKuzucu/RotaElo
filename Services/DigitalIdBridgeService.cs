using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using RotaElo.Models;

namespace RotaElo.Services;

public sealed record DigitalIdPomodoroSyncPayload(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("remaining_sec")] int RemainingSeconds,
    [property: JsonPropertyName("label")] string Label);

public sealed record DigitalIdIdleGifPayload(
    [property: JsonPropertyName("id")] string Id);

public sealed record DigitalIdFaceitPayload(
    [property: JsonPropertyName("elo")] int Elo,
    [property: JsonPropertyName("level")] int Level);

public sealed record DigitalIdTaskItem(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("done")] bool Done);

public sealed record DigitalIdIdleGifOption(string Id, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record DigitalIdBridgeStatus(
    bool IsConnected,
    bool IsPortBusy,
    string Message);

/// <summary>
/// Compact single-line ESP-32S wire payload (&lt; 1 KB UTF-8, '\n'-terminated):
/// {"type":"sync","pomodoro":{"state":"running","remaining_sec":1480,"label":"EE201"},"idle_gif":{"id":"retro_cat"},"faceit":{"elo":2100,"level":10},"tasks":[{"title":"...","done":false}],"media":{"playing":true,"title":"...","artist":"...","pos_sec":42,"dur_sec":210}}
/// </summary>
public sealed record DigitalIdPayload(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("pomodoro")] DigitalIdPomodoroSyncPayload Pomodoro,
    [property: JsonPropertyName("idle_gif")] DigitalIdIdleGifPayload IdleGif,
    [property: JsonPropertyName("faceit")] DigitalIdFaceitPayload Faceit,
    [property: JsonPropertyName("tasks")] List<DigitalIdTaskItem> Tasks,
    [property: JsonPropertyName("media")] MediaPlaybackSnapshot Media);

/// <summary>
/// Minimal serial port transport abstraction so unit tests can verify framing,
/// rate limiting, port-busy reporting, and disconnect recovery without hardware.
/// </summary>
public interface ISerialPortTransport : IDisposable
{
    bool IsOpen { get; }
    bool LastOpenPortBusy => false;
    string? LastErrorMessage => null;
    bool SupportsReadAck => false;
    bool TryOpen(string portName, int baudRate);
    bool TryWriteLine(string jsonLine);
    string ReadAvailable() => string.Empty;
    void Close();
}

/// <summary>
/// Zero-dependency Win32 kernel32.dll P/Invoke serial port writer (115200 8N1, non-blocking,
/// DTR/RTS disabled to prevent ESP-32S auto-reset boot loops, port-busy detection, hot-unplug resilient).
/// </summary>
public sealed class Win32SerialPortTransport : ISerialPortTransport
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const int ErrorFileNotFound = 2;
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    private IntPtr _handle = InvalidHandleValue;

    public bool IsOpen => _handle != InvalidHandleValue && _handle != IntPtr.Zero;
    public bool LastOpenPortBusy { get; private set; }
    public string? LastErrorMessage { get; private set; }
    public bool SupportsReadAck => true;

    public bool TryOpen(string portName, int baudRate = 115200)
    {
        Close();
        LastOpenPortBusy = false;
        LastErrorMessage = null;

        if (string.IsNullOrWhiteSpace(portName))
            return false;

        string cleanPort = portName.Trim().ToUpperInvariant();
        string devicePath = cleanPort.StartsWith(@"\\.\", StringComparison.Ordinal)
            ? cleanPort
            : @"\\.\" + cleanPort;

        IntPtr h = CreateFileW(
            devicePath,
            GenericRead | GenericWrite,
            0,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal,
            IntPtr.Zero);

        if (h == InvalidHandleValue || h == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == ErrorAccessDenied || err == ErrorSharingViolation)
            {
                LastOpenPortBusy = true;
                LastErrorMessage = $"{cleanPort} meşgul (Serial Monitor veya başka bir uygulama portu kullanıyor)";
            }
            else if (err == ErrorFileNotFound)
            {
                LastErrorMessage = $"{cleanPort} bağlı değil";
            }
            else
            {
                LastErrorMessage = $"{cleanPort} açılamadı (hata {err})";
            }
            return false;
        }

        try
        {
            var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf<DCB>() };
            if (!GetCommState(h, ref dcb))
            {
                LastErrorMessage = $"{cleanPort} yapılandırması okunamadı";
                CloseHandle(h);
                return false;
            }

            dcb.BaudRate = (uint)Math.Max(1200, baudRate);
            dcb.ByteSize = 8;
            dcb.Parity = 0;   // NOPARITY
            dcb.StopBits = 0; // ONESTOPBIT

            // fBinary=1; disable CTS/DSR/XON/XOFF flow control and DTR/RTS (DtrEnable=false, RtsEnable=false)
            // Bits: fOutxCtsFlow(2), fOutxDsrFlow(3), fDtrControl(4..5), fOutX(8), fInX(9), fRtsControl(12..13)
            dcb.Flags |= 0x0001u;
            dcb.Flags &= ~(0x0004u | 0x0008u | 0x0030u | 0x0100u | 0x0200u | 0x3000u);

            if (!SetCommState(h, ref dcb))
            {
                LastErrorMessage = $"{cleanPort} baud/DCB ayarı uygulanamadı";
                CloseHandle(h);
                return false;
            }

            var timeouts = new COMMTIMEOUTS
            {
                ReadIntervalTimeout = uint.MaxValue,
                ReadTotalTimeoutMultiplier = 0,
                ReadTotalTimeoutConstant = 0,
                WriteTotalTimeoutMultiplier = 10,
                WriteTotalTimeoutConstant = 400
            };

            if (!SetCommTimeouts(h, ref timeouts))
            {
                LastErrorMessage = $"{cleanPort} zaman aşımı ayarı uygulanamadı";
                CloseHandle(h);
                return false;
            }

            _handle = h;
            return true;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            try { CloseHandle(h); } catch { }
            return false;
        }
    }

    public bool TryWriteLine(string jsonLine)
    {
        if (!IsOpen) return false;

        try
        {
            string line = jsonLine.EndsWith('\n') ? jsonLine : jsonLine + "\n";
            byte[] bytes = Encoding.UTF8.GetBytes(line);
            bool ok = WriteFile(_handle, bytes, (uint)bytes.Length, out uint written, IntPtr.Zero);
            if (!ok || written != bytes.Length)
            {
                LastErrorMessage = "USB bağlantısı koptu";
                Close();
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            Close();
            return false;
        }
    }

    /// <summary>
    /// Non-blocking Win32 RX read: inspects cbInQue via ClearCommError and reads only
    /// already-buffered bytes (0 ms stall) so ACKs work and RX FIFO never clogs.
    /// </summary>
    public string ReadAvailable()
    {
        if (!IsOpen) return string.Empty;

        try
        {
            if (!ClearCommError(_handle, out _, out var stat) || stat.cbInQue == 0)
                return string.Empty;

            uint toRead = Math.Min(stat.cbInQue, 4096u);
            byte[] buf = new byte[toRead];
            if (!ReadFile(_handle, buf, toRead, out uint bytesRead, IntPtr.Zero) || bytesRead == 0)
                return string.Empty;

            return Encoding.UTF8.GetString(buf, 0, (int)bytesRead);
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Close()
    {
        if (_handle != InvalidHandleValue && _handle != IntPtr.Zero)
        {
            try { CloseHandle(_handle); } catch { }
            _handle = InvalidHandleValue;
        }
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct DCB
    {
        public uint DCBlength;
        public uint BaudRate;
        public uint Flags;
        public ushort wReserved;
        public ushort XonLim;
        public ushort XoffLim;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public sbyte XonChar;
        public sbyte XoffChar;
        public sbyte ErrorChar;
        public sbyte EofChar;
        public sbyte EvtChar;
        public ushort wReserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMMTIMEOUTS
    {
        public uint ReadIntervalTimeout;
        public uint ReadTotalTimeoutMultiplier;
        public uint ReadTotalTimeoutConstant;
        public uint WriteTotalTimeoutMultiplier;
        public uint WriteTotalTimeoutConstant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMSTAT
    {
        public uint Flags;
        public uint cbInQue;
        public uint cbOutQue;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(IntPtr hFile, ref DCB lpDCB);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(IntPtr hFile, ref DCB lpDCB);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(IntPtr hFile, ref COMMTIMEOUTS lpCommTimeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ClearCommError(IntPtr hFile, out uint lpErrors, out COMSTAT lpStat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(
        IntPtr hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(
        IntPtr hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}

/// <summary>
/// Background USB serial bridge for the ESP-32S Digital ID Card (115200 baud, DTR/RTS off,
/// single-line '\n'-delimited JSON &lt; 1 KB). Never blocks UI, auto-reconnects on unplug/replug,
/// reports busy COM ports clearly, and streams Pomodoro, FACEIT, today-only special tasks,
/// idle_gif, and local Windows Apple Music GSMTC state at up to 1–2 Hz.
/// </summary>
public sealed class DigitalIdBridgeService : IDisposable
{
    public const int BaudRate = 115200;
    public const int MaxSpecialTasks = 3;
    public const int MaxSyncTasks = 5;
    public const int MaxWireFrameBytes = 1024;
    public const string DefaultIdleGifId = "gengar";

    public static readonly IReadOnlyList<DigitalIdIdleGifOption> IdleGifOptions =
    [
        new("gengar",    "Gengar (Tam Ekran)"),
        new("retro_cat", "Retro Kedi"),
        new("cyber_cat", "Piksel Kedi"),
        new("waveform",  "EE Dalga (Waveform)"),
        new("coffee",    "Kahve Buharı"),
        new("radar",     "Minimal Radar")
    ];

    public static readonly TimeSpan MinEventRateInterval = TimeSpan.FromMilliseconds(500); // max 2 Hz burst cap
    public static readonly TimeSpan ActiveTickInterval = TimeSpan.FromSeconds(1);          // 1 Hz while Pomodoro/Media active
    public static readonly TimeSpan IdleHeartbeatInterval = TimeSpan.FromSeconds(15);      // 15s idle heartbeat
    public static readonly TimeSpan ReconnectRetryInterval = TimeSpan.FromSeconds(3);

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ISerialPortTransport _transport;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

    private CancellationTokenSource? _cts;
    private Task? _workerTask;

    private bool _enabled;
    private string _portName = string.Empty;
    private string _activeOpenPort = string.Empty;
    private DigitalIdPayload? _latestPayload;
    private bool _dirty;
    private bool _isConnected;
    private bool _isPortBusy;
    private string _statusMessage = "Bekleniyor";

    public event Action<bool>? ConnectionStateChanged;
    public event Action<DigitalIdBridgeStatus>? StatusChanged;

    public bool IsConnected
    {
        get { lock (_stateLock) return _isConnected; }
    }

    public bool IsPortBusy
    {
        get { lock (_stateLock) return _isPortBusy; }
    }

    public string StatusMessage
    {
        get { lock (_stateLock) return _statusMessage; }
    }

    public DigitalIdBridgeStatus CurrentStatus
    {
        get { lock (_stateLock) return new DigitalIdBridgeStatus(_isConnected, _isPortBusy, _statusMessage); }
    }

    public bool IsEnabled
    {
        get { lock (_stateLock) return _enabled; }
    }

    public string PortName
    {
        get { lock (_stateLock) return _portName; }
    }

    public DigitalIdBridgeService(ISerialPortTransport? transport = null)
    {
        _transport = transport ?? new Win32SerialPortTransport();
    }

    /// <summary>
    /// Enumerates active Windows COM ports cleanly via Registry (zero NuGet dependencies).
    /// </summary>
    public static List<string> GetAvailableComPorts()
    {
        var ports = new List<string>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (key != null)
            {
                foreach (string valueName in key.GetValueNames())
                {
                    if (key.GetValue(valueName) is string port && !string.IsNullOrWhiteSpace(port))
                    {
                        string trimmed = port.Trim().ToUpperInvariant();
                        if (!ports.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                            ports.Add(trimmed);
                    }
                }
            }
        }
        catch { }

        return ports
            .OrderBy(ExtractComPortNumber)
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ExtractComPortNumber(string port)
    {
        if (port.StartsWith("COM", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(port.AsSpan(3), out int num))
            return num;
        return int.MaxValue;
    }

    /// <summary>
    /// Filters ONLY today's one-off special tasks, homework deadlines, exams, or day-specific events.
    /// Strictly excludes daily/recurring Habits, weekly Timetable CourseSessions, Addictions, and Roadmap items.
    /// </summary>
    public static List<string> GetTodaySpecialTasks(AppData data, DateOnly? todayOverride = null)
    {
        return GetTodaySpecialTaskItems(data, todayOverride, MaxSpecialTasks)
            .Select(t => t.Title)
            .ToList();
    }

    /// <summary>
    /// Filters ONLY today's one-off special tasks/events with completion flag for the ESP-32S sync payload.
    /// Incomplete items come first, then chronological time, then priority.
    /// </summary>
    public static List<DigitalIdTaskItem> GetTodaySpecialTaskItems(
        AppData data,
        DateOnly? todayOverride = null,
        int maxCount = MaxSyncTasks)
    {
        if (data.Tasks == null || data.Tasks.Count == 0)
            return [];

        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        string todayKey = RpgEngine.ToDateKey(today);

        return data.Tasks
            .Where(t =>
                t != null &&
                string.Equals(t.DateKey, todayKey, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(t.Title))
            .OrderBy(t => t.Kind != EntryKind.Reminder && t.IsCompleted ? 1 : 0)
            .ThenBy(t => RpgEngine.GetStartTimeSortKey(t.StartTime ?? t.EndTime))
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.CreatedAt)
            .Take(Math.Clamp(maxCount, 1, 10))
            .Select(t => new DigitalIdTaskItem(
                Title: FormatSpecialTaskLabel(t),
                Done: t.Kind != EntryKind.Reminder && t.IsCompleted))
            .ToList();
    }

    private static string FormatSpecialTaskLabel(ScheduledTask task)
    {
        string title = string.Join(' ', task.Title.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        string? timeStr = RpgEngine.NormalizeTimeString(task.StartTime)
            ?? RpgEngine.NormalizeTimeString(task.EndTime);

        if (!string.IsNullOrEmpty(timeStr) && !title.Contains(timeStr, StringComparison.Ordinal))
            return $"{title} {timeStr}";

        return title;
    }

    /// <summary>
    /// Normalizes the idle GIF identifier against supported firmware presets.
    /// </summary>
    public static string NormalizeIdleGifId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return DefaultIdleGifId;
        string clean = id.Trim().ToLowerInvariant();
        foreach (var opt in IdleGifOptions)
        {
            if (string.Equals(opt.Id, clean, StringComparison.Ordinal))
                return opt.Id;
        }
        return DefaultIdleGifId;
    }

    /// <summary>
    /// Resolves legacy phase state: "WORK", "BREAK", "PAUSED", or "IDLE".
    /// </summary>
    public static string ResolvePomodoroState(PomodoroService pomodoro)
    {
        if (pomodoro.IsRunning && pomodoro.RemainingSeconds > 0)
            return pomodoro.CurrentPhase == PomodoroPhase.Focus ? "WORK" : "BREAK";

        if (pomodoro.RemainingSeconds > 0 && pomodoro.RemainingSeconds < pomodoro.TotalPhaseSeconds)
            return "PAUSED";

        return "IDLE";
    }

    /// <summary>
    /// Resolves canonical sync Pomodoro state: "running", "paused", or "idle".
    /// </summary>
    public static string ResolvePomodoroSyncState(PomodoroService pomodoro)
    {
        if (pomodoro.IsRunning && pomodoro.RemainingSeconds > 0)
            return "running";

        if (pomodoro.RemainingSeconds > 0 && pomodoro.RemainingSeconds < pomodoro.TotalPhaseSeconds)
            return "paused";

        return "idle";
    }

    /// <summary>
    /// Builds the exact immutable ESP-32S sync payload combining RotaElo state and local Apple Music media.
    /// </summary>
    public static DigitalIdPayload BuildPayload(
        AppData data,
        PomodoroService pomodoro,
        DateOnly? todayOverride = null,
        MediaPlaybackSnapshot? media = null)
    {
        DateOnly today = todayOverride ?? DateOnly.FromDateTime(DateTime.Today);
        var eloInfo = EloService.GetCurrentLevelInfo(data, today);

        string syncState = ResolvePomodoroSyncState(pomodoro);
        int remSec = syncState == "idle" ? 0 : Math.Max(0, pomodoro.RemainingSeconds);
        string label = !string.IsNullOrWhiteSpace(pomodoro.SessionLabel)
            ? pomodoro.SessionLabel.Trim()
            : $"{pomodoro.FocusMinutes}/{pomodoro.BreakMinutes}";

        var pomoPayload = new DigitalIdPomodoroSyncPayload(
            State: syncState,
            RemainingSeconds: remSec,
            Label: Truncate(label, 32));

        var idleGifPayload = new DigitalIdIdleGifPayload(
            Id: NormalizeIdleGifId(data.Settings.DigitalIdIdleGifId));

        var faceitPayload = new DigitalIdFaceitPayload(
            Elo: eloInfo.Elo,
            Level: eloInfo.Level);

        var tasks = GetTodaySpecialTaskItems(data, today, MaxSyncTasks)
            .Select(t => t with { Title = Truncate(t.Title, 52) })
            .ToList();

        var rawMedia = media ?? MediaPlaybackSnapshot.Empty;
        var safeMedia = new MediaPlaybackSnapshot(
            Playing: rawMedia.Playing,
            Title: Truncate(rawMedia.Title, 64),
            Artist: Truncate(rawMedia.Artist, 48),
            PosSec: Math.Max(0, rawMedia.PosSec),
            DurSec: Math.Max(0, rawMedia.DurSec),
            Source: string.IsNullOrWhiteSpace(rawMedia.Source) ? "apple" : rawMedia.Source.Trim().ToLowerInvariant(),
            ArtId: Math.Max(0, rawMedia.ArtId),
            AccentRgb565: Math.Clamp(rawMedia.AccentRgb565, 0, 0xFFFF),
            CoverRgb565: rawMedia.CoverRgb565);

        return new DigitalIdPayload(
            Type: "sync",
            Pomodoro: pomoPayload,
            IdleGif: idleGifPayload,
            Faceit: faceitPayload,
            Tasks: tasks,
            Media: safeMedia);
    }

    /// <summary>
    /// Serializes a DigitalIdPayload into a compact single-line JSON string (without trailing newline),
    /// guaranteed to fit strictly under 1 KB UTF-8 including the terminating '\n'.
    /// </summary>
    public static string SerializePayload(DigitalIdPayload payload)
    {
        var current = payload;
        string json = JsonSerializer.Serialize(current, WireJsonOptions);
        if (Encoding.UTF8.GetByteCount(json) + 1 < MaxWireFrameBytes)
            return json;

        // Progressive compacting if user has unusually long titles/Unicode strings
        current = current with
        {
            Pomodoro = current.Pomodoro with { Label = Truncate(current.Pomodoro.Label, 20) },
            Media = current.Media with
            {
                Title = Truncate(current.Media.Title, 40),
                Artist = Truncate(current.Media.Artist, 32)
            },
            Tasks = current.Tasks
                .Take(3)
                .Select(t => t with { Title = Truncate(t.Title, 36) })
                .ToList()
        };

        json = JsonSerializer.Serialize(current, WireJsonOptions);
        if (Encoding.UTF8.GetByteCount(json) + 1 < MaxWireFrameBytes)
            return json;

        // Final safety trim (keeps core pomodoro/faceit/media intact and trims task count if still >= 1 KB)
        var trimmedTasks = current.Tasks.ToList();
        while (trimmedTasks.Count > 0 && Encoding.UTF8.GetByteCount(json) + 1 >= MaxWireFrameBytes)
        {
            trimmedTasks.RemoveAt(trimmedTasks.Count - 1);
            current = current with { Tasks = trimmedTasks };
            json = JsonSerializer.Serialize(current, WireJsonOptions);
        }

        return json;
    }

    /// <summary>
    /// Serializes a DigitalIdPayload into the exact newline-terminated wire frame (&lt; 1 KB) sent over USB serial.
    /// </summary>
    public static string SerializeWireFrame(DigitalIdPayload payload) =>
        SerializePayload(payload) + "\n";

    private static string Truncate(string? value, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string clean = value.Trim().Replace('\r', ' ').Replace('\n', ' ');
        return clean.Length <= maxChars ? clean : clean[..(maxChars - 1)] + "…";
    }

    public void Start()
    {
        if (_workerTask != null) return;
        _cts = new CancellationTokenSource();
        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    public void Configure(bool enabled, string? comPort)
    {
        string normalized = (comPort ?? string.Empty).Trim().ToUpperInvariant();
        bool portChanged;
        lock (_stateLock)
        {
            portChanged = !string.Equals(_portName, normalized, StringComparison.OrdinalIgnoreCase);
            _enabled = enabled;
            _portName = normalized;
            _dirty = true;
            if (!enabled || portChanged)
                _activeOpenPort = string.Empty;
        }
        SignalWake();
    }

    /// <summary>
    /// Publishes the latest immutable snapshot from the UI or media thread without blocking.
    /// </summary>
    public void UpdateSnapshot(DigitalIdPayload payload)
    {
        lock (_stateLock)
        {
            _latestPayload = payload;
            _dirty = true;
        }
        SignalWake();
    }

    private void SignalWake()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0)
                _wakeSignal.Release();
        }
        catch { }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        DateTime lastSentUtc = DateTime.MinValue;
        DateTime lastReconnectAttemptUtc = DateTime.MinValue;
        string? lastSentJson = null;
        int lastSentArtId = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                bool enabled;
                string portName;
                string openPort;
                DigitalIdPayload? payload;
                bool dirty;

                lock (_stateLock)
                {
                    enabled = _enabled;
                    portName = _portName;
                    openPort = _activeOpenPort;
                    payload = _latestPayload;
                    dirty = _dirty;
                }

                if (!enabled || string.IsNullOrWhiteSpace(portName))
                {
                    if (_transport.IsOpen)
                        _transport.Close();
                    SetBridgeStatus(false, false, enabled ? "COM port seçilmedi" : "Kapalı");
                    lastSentJson = null;
                    lastSentArtId = 0;
                    await WaitWakeOrDelayAsync(TimeSpan.FromSeconds(5), ct);
                    continue;
                }

                if (_transport.IsOpen && !string.Equals(openPort, portName, StringComparison.OrdinalIgnoreCase))
                {
                    _transport.Close();
                    SetBridgeStatus(false, false, "Port değiştiriliyor...");
                    lastSentJson = null;
                    lastSentArtId = 0;
                }

                if (!_transport.IsOpen)
                {
                    DateTime now = DateTime.UtcNow;
                    if (now - lastReconnectAttemptUtc >= ReconnectRetryInterval)
                    {
                        lastReconnectAttemptUtc = now;
                        if (_transport.TryOpen(portName, BaudRate))
                        {
                            lock (_stateLock) _activeOpenPort = portName;
                            SetBridgeStatus(true, false, $"Bağlı ({portName})");
                            lastSentJson = null;
                            lastSentArtId = 0;
                        }
                        else
                        {
                            bool busy = _transport.LastOpenPortBusy;
                            string msg = !string.IsNullOrWhiteSpace(_transport.LastErrorMessage)
                                ? _transport.LastErrorMessage!
                                : $"Bekleniyor ({portName})";
                            SetBridgeStatus(false, busy, msg);
                        }
                    }

                    if (!_transport.IsOpen)
                    {
                        await WaitWakeOrDelayAsync(ReconnectRetryInterval, ct);
                        continue;
                    }
                }

                if (payload == null)
                {
                    await WaitWakeOrDelayAsync(TimeSpan.FromSeconds(1), ct);
                    continue;
                }

                bool isFastStreamActive =
                    (payload.Pomodoro.State == "running" && payload.Pomodoro.RemainingSeconds > 0) ||
                    payload.Media.Playing;

                TimeSpan periodicInterval = isFastStreamActive ? ActiveTickInterval : IdleHeartbeatInterval;
                DateTime utcNow = DateTime.UtcNow;
                string json = SerializePayload(payload);

                // Drain any pending ESP-32S reply bytes so Windows RX FIFO never clogs;
                // if ESP-32S just rebooted ({"rx":"boot"}), force immediate sync + cover resend!
                string pendingRx = _transport.ReadAvailable();
                if (!string.IsNullOrEmpty(pendingRx) &&
                    pendingRx.Contains("\"rx\":\"boot\"", StringComparison.Ordinal))
                {
                    lastSentJson = null;
                    lastSentArtId = 0;
                }

                bool contentChanged = !string.Equals(json, lastSentJson, StringComparison.Ordinal);
                TimeSpan sinceLastSend = utcNow - lastSentUtc;
                bool periodicElapsed = sinceLastSend >= periodicInterval;
                bool rateCapPassed = sinceLastSend >= MinEventRateInterval;

                // Send immediately on state change (capped at max 2 Hz), or at 1 Hz when Pomodoro/media active,
                // or 15s heartbeat when idle.
                bool shouldSend = (contentChanged && (lastSentJson == null || rateCapPassed)) || periodicElapsed;

                if (shouldSend)
                {
                    if (_transport.TryWriteLine(json))
                    {
                        lastSentJson = json;
                        lastSentUtc = utcNow;
                        lock (_stateLock) _dirty = false;
                        SetBridgeStatus(true, false, $"Bağlı ({portName})");

                        // Stream 72x72 RGB565 album cover ONCE per song change (18 compact < 900 B strips)
                        if (payload.Media.ArtId > 0 &&
                            payload.Media.ArtId != lastSentArtId &&
                            payload.Media.CoverRgb565 is { Length: MediaPlaybackSnapshot.CoverByteCount } coverBytes)
                        {
                            bool artOk = await StreamAlbumArtAsync(payload.Media.ArtId, coverBytes, ct);
                            if (artOk)
                            {
                                lastSentArtId = payload.Media.ArtId;
                            }
                            else if (!_transport.IsOpen)
                            {
                                lock (_stateLock) _activeOpenPort = string.Empty;
                                lastSentJson = null;
                                lastSentArtId = 0;
                                lastReconnectAttemptUtc = DateTime.UtcNow;
                                await WaitWakeOrDelayAsync(ReconnectRetryInterval, ct);
                                continue;
                            }
                        }
                        else if (payload.Media.ArtId == 0)
                        {
                            lastSentArtId = 0;
                        }
                    }
                    else
                    {
                        _transport.Close();
                        lock (_stateLock) _activeOpenPort = string.Empty;
                        string errMsg = !string.IsNullOrWhiteSpace(_transport.LastErrorMessage)
                            ? _transport.LastErrorMessage!
                            : "Bağlantı koptu, yeniden deneniyor...";
                        SetBridgeStatus(false, false, errMsg);
                        lastSentJson = null;
                        lastSentArtId = 0;
                        lastReconnectAttemptUtc = utcNow;
                        await WaitWakeOrDelayAsync(ReconnectRetryInterval, ct);
                        continue;
                    }
                }
                else if (dirty && !contentChanged)
                {
                    lock (_stateLock) _dirty = false;
                }

                TimeSpan nextWait = contentChanged && !rateCapPassed
                    ? MinEventRateInterval - sinceLastSend
                    : periodicInterval - (DateTime.UtcNow - lastSentUtc);

                if (nextWait < TimeSpan.FromMilliseconds(100))
                    nextWait = TimeSpan.FromMilliseconds(100);
                if (isFastStreamActive && nextWait > ActiveTickInterval)
                    nextWait = ActiveTickInterval;

                await WaitWakeOrDelayAsync(nextWait, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { _transport.Close(); } catch { }
                SetBridgeStatus(false, false, "Seri port hatası, yeniden bağlanılıyor...");
                await WaitWakeOrDelayAsync(ReconnectRetryInterval, ct);
            }
        }

        try { _transport.Close(); } catch { }
        SetBridgeStatus(false, false, "Kapalı");
    }

    private async Task WaitWakeOrDelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await _wakeSignal.WaitAsync(delay, ct);
        }
        catch (OperationCanceledException) { }
    }

    private async Task<bool> StreamAlbumArtAsync(int artId, byte[] coverRgb565, CancellationToken ct)
    {
        const int width = MediaPlaybackSnapshot.CoverSize;  // 72
        const int height = MediaPlaybackSnapshot.CoverSize; // 72
        const int rowsPerChunk = 4;                         // 72 * 4 * 2 = 576 B -> 768 B Base64 (~815 B line, 18 strips)
        const int rowBytes = width * 2;

        // Give ESP-32S 120 ms to finish fast SPI page switch (~18 ms on Core 1) before streaming cover
        await Task.Delay(120, ct);
        _ = _transport.ReadAvailable();

        int startRow = 0;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            int stripDelayMs = attempt == 0 ? 74 : 84; // ~71 ms wire time at 115200 baud + clean Core 1 margin
            var rxAccum = new StringBuilder(256);

            for (int y = startRow; y < height; y += rowsPerChunk)
            {
                if (ct.IsCancellationRequested || !_transport.IsOpen)
                    return false;

                // Abort early if user switched songs mid-transfer
                lock (_stateLock)
                {
                    if (_latestPayload != null && _latestPayload.Media.ArtId != artId)
                        return false;
                }

                int h = Math.Min(rowsPerChunk, height - y);
                int byteLen = h * rowBytes;
                string b64 = Convert.ToBase64String(coverRgb565, y * rowBytes, byteLen);
                string frame = $"{{\"type\":\"art\",\"id\":{artId},\"y\":{y},\"h\":{h},\"d\":\"{b64}\"}}";

                if (!_transport.TryWriteLine(frame))
                    return false;

                await Task.Delay(stripDelayMs, ct);
                string rxChunk = _transport.ReadAvailable();
                if (!string.IsNullOrEmpty(rxChunk))
                    rxAccum.Append(rxChunk);
            }

            if (!_transport.SupportsReadAck)
                return true;

            // Wait up to 240 ms for ESP-32S bitmask-verified "art_done" confirmation
            string expectedDone = $"\"rx\":\"art_done\",\"id\":{artId}";
            string expectedMiss = $"\"rx\":\"art_miss\",\"id\":{artId}";
            DateTime ackDeadline = DateTime.UtcNow.AddMilliseconds(240);

            while (DateTime.UtcNow < ackDeadline && !ct.IsCancellationRequested)
            {
                string rxNow = _transport.ReadAvailable();
                if (!string.IsNullOrEmpty(rxNow))
                    rxAccum.Append(rxNow);

                string fullRx = rxAccum.ToString();
                if (fullRx.Contains(expectedDone, StringComparison.Ordinal) ||
                    fullRx.Contains("\"rx\":\"art_done\"}", StringComparison.Ordinal))
                {
                    return true;
                }

                if (fullRx.Contains(expectedMiss, StringComparison.Ordinal))
                {
                    // Resume right from the first missing row reported by ESP-32S
                    startRow = ExtractFirstMissingRow(fullRx, rowsPerChunk);
                    break;
                }

                await Task.Delay(25, ct);
            }

            // If no ACK arrived at all (e.g., ESP-32S was rebooting), retry cleanly from row 0 once
            if (attempt == 0)
            {
                await Task.Delay(180, ct);
                _ = _transport.ReadAvailable();
            }
        }

        return true;
    }

    private static int ExtractFirstMissingRow(string rxText, int rowsPerChunk)
    {
        const string marker = "\"first\":";
        int idx = rxText.LastIndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return 0;

        int start = idx + marker.Length;
        int end = start;
        while (end < rxText.Length && char.IsDigit(rxText[end]))
            end++;

        if (end > start && int.TryParse(rxText[start..end], out int row) && row >= 0 && row < MediaPlaybackSnapshot.CoverSize)
            return (row / rowsPerChunk) * rowsPerChunk;

        return 0;
    }

    private void SetBridgeStatus(bool connected, bool portBusy, string message)
    {
        bool connChanged;
        bool statusChanged;
        DigitalIdBridgeStatus snapshot;

        lock (_stateLock)
        {
            connChanged = _isConnected != connected;
            statusChanged = connChanged || _isPortBusy != portBusy || !string.Equals(_statusMessage, message, StringComparison.Ordinal);
            _isConnected = connected;
            _isPortBusy = portBusy;
            _statusMessage = message;
            snapshot = new DigitalIdBridgeStatus(connected, portBusy, message);
        }

        if (connChanged)
        {
            try { ConnectionStateChanged?.Invoke(connected); } catch { }
        }
        if (statusChanged)
        {
            try { StatusChanged?.Invoke(snapshot); } catch { }
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            SignalWake();
            _workerTask?.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch { }

        try { _transport.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _wakeSignal.Dispose(); } catch { }
    }
}
