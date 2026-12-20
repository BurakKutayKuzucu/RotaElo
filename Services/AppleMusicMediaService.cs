using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RotaElo.Services;

/// <summary>
/// Immutable live media snapshot sent strictly to the local ESP-32S USB bridge
/// (never written to Supabase). Includes optional 72x72 RGB565 album cover bytes
/// streamed once per track change over USB serial.
/// </summary>
public sealed record MediaPlaybackSnapshot(
    [property: JsonPropertyName("playing")] bool Playing,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("artist")] string Artist,
    [property: JsonPropertyName("pos_sec")] int PosSec,
    [property: JsonPropertyName("dur_sec")] int DurSec,
    [property: JsonPropertyName("src")] string Source = "apple",
    [property: JsonPropertyName("art_id")] int ArtId = 0,
    [property: JsonPropertyName("accent")] int AccentRgb565 = 0,
    [property: JsonIgnore] byte[]? CoverRgb565 = null)
{
    public const int CoverSize = 72;
    public const int CoverByteCount = CoverSize * CoverSize * 2; // 10,368 bytes RGB565

    public static readonly MediaPlaybackSnapshot Empty = new(false, string.Empty, string.Empty, 0, 0);

    [JsonIgnore]
    public bool HasTrack => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Artist);
}

public sealed record RawMediaSessionSample(
    string SourceAppUserModelId,
    bool IsPlaying,
    string Title,
    string Artist,
    string AlbumTitle,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset? LastUpdatedUtc,
    int ArtId = 0,
    int AccentRgb565 = 0,
    byte[]? CoverRgb565 = null);

/// <summary>
/// Abstraction over Windows GSMTC so Apple Music filtering, live position interpolation,
/// and change detection can be deterministically unit tested without Apple Music running.
/// </summary>
public interface IMediaSessionProvider : IDisposable
{
    event Action? SessionStateInvalidated;
    Task InitializeAsync(CancellationToken ct);
    Task<IReadOnlyList<RawMediaSessionSample>> ReadSessionsAsync(CancellationToken ct);
}

/// <summary>
/// Tracks live Apple Music playback on Windows via native WinRT
/// GlobalSystemMediaTransportControlsSessionManager (GSMTC) events + short polling fallback.
/// Zero external NuGet packages; media state is kept strictly local (never synced to Supabase).
/// </summary>
public sealed class AppleMusicMediaService : IDisposable
{
    public static readonly TimeSpan PlayingPollInterval = TimeSpan.FromMilliseconds(950);
    public static readonly TimeSpan IdlePollInterval = TimeSpan.FromMilliseconds(2500);

    private readonly IMediaSessionProvider _provider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly object _lock = new();

    private CancellationTokenSource? _cts;
    private Task? _workerTask;
    private MediaPlaybackSnapshot _current = MediaPlaybackSnapshot.Empty;

    public event Action<MediaPlaybackSnapshot>? MediaChanged;

    public MediaPlaybackSnapshot CurrentSnapshot
    {
        get { lock (_lock) return _current; }
    }

    public AppleMusicMediaService(
        IMediaSessionProvider? provider = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _provider = provider ?? new WinRtGsmtcMediaProvider();
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _provider.SessionStateInvalidated += SignalWake;
    }

    public void Start()
    {
        if (_workerTask != null) return;
        _cts = new CancellationTokenSource();
        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    /// <summary>
    /// Matches official Windows Apple Music / iTunes AppUserModelIds.
    /// </summary>
    public static bool IsAppleMusicAppId(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
            return false;

        string id = appUserModelId.Trim();
        return id.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase)
            || id.Contains("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase)
            || id.Contains("iTunes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Matches official Windows Spotify desktop / Microsoft Store AppUserModelIds.
    /// </summary>
    public static bool IsSpotifyAppId(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
            return false;

        string id = appUserModelId.Trim();
        return id.Contains("Spotify", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSupportedMusicAppId(string? appUserModelId) =>
        IsAppleMusicAppId(appUserModelId) || IsSpotifyAppId(appUserModelId);

    public static string ResolveMediaSource(string? appUserModelId) =>
        IsSpotifyAppId(appUserModelId) ? "spotify" : "apple";

    /// <summary>
    /// Selects the active Apple Music / Spotify session (preferring actively playing),
    /// normalizes metadata, preserves 72x72 RGB565 cover bytes, and interpolates live position.
    /// </summary>
    public static MediaPlaybackSnapshot SelectAppleMusicSnapshot(
        IReadOnlyList<RawMediaSessionSample> sessions,
        DateTimeOffset utcNow)
    {
        if (sessions == null || sessions.Count == 0)
            return MediaPlaybackSnapshot.Empty;

        RawMediaSessionSample? match = null;
        foreach (var s in sessions)
        {
            if (s == null || !IsSupportedMusicAppId(s.SourceAppUserModelId))
                continue;

            if (match == null || (s.IsPlaying && !match.IsPlaying))
                match = s;
        }

        if (match == null)
            return MediaPlaybackSnapshot.Empty;

        string title = NormalizeMediaText(match.Title);
        string artist = NormalizeAppleMusicArtist(match.Artist, match.AlbumTitle);

        int durSec = Math.Max(0, (int)Math.Round(match.Duration.TotalSeconds));
        double rawPos = Math.Max(0, match.Position.TotalSeconds);

        if (match.IsPlaying && match.LastUpdatedUtc.HasValue)
        {
            double elapsed = (utcNow - match.LastUpdatedUtc.Value).TotalSeconds;
            if (elapsed > 0 && elapsed < 12 * 3600)
                rawPos += elapsed;
        }

        int posSec = (int)Math.Floor(Math.Max(0, rawPos));
        if (durSec > 0 && posSec > durSec)
            posSec = durSec;

        bool hasTrack = !string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(artist);
        if (!hasTrack && !match.IsPlaying)
            return MediaPlaybackSnapshot.Empty;

        return new MediaPlaybackSnapshot(
            Playing: match.IsPlaying,
            Title: title,
            Artist: artist,
            PosSec: posSec,
            DurSec: durSec,
            Source: ResolveMediaSource(match.SourceAppUserModelId),
            ArtId: match.ArtId,
            AccentRgb565: match.AccentRgb565,
            CoverRgb565: match.CoverRgb565);
    }

    private static string NormalizeMediaText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        return string.Join(' ', raw.Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Apple Music on Windows formats Artist as "Artist — Album" (em-dash), even when AlbumTitle is empty.
    /// Strips the redundant album suffix cleanly so the compact TFT display shows the artist clearly.
    /// </summary>
    private static string NormalizeAppleMusicArtist(string? artistRaw, string? albumRaw)
    {
        string artist = NormalizeMediaText(artistRaw);
        string album = NormalizeMediaText(albumRaw);
        if (string.IsNullOrEmpty(artist))
            return string.Empty;

        if (!string.IsNullOrEmpty(album))
        {
            string emDashSuffix = $" — {album}";
            if (artist.EndsWith(emDashSuffix, StringComparison.OrdinalIgnoreCase) && artist.Length > emDashSuffix.Length)
                artist = artist[..^emDashSuffix.Length].Trim();

            string hyphenSuffix = $" - {album}";
            if (artist.EndsWith(hyphenSuffix, StringComparison.OrdinalIgnoreCase) && artist.Length > hyphenSuffix.Length)
                artist = artist[..^hyphenSuffix.Length].Trim();
        }
        else
        {
            int emIdx = artist.IndexOf(" — ", StringComparison.Ordinal);
            if (emIdx > 0)
                artist = artist[..emIdx].Trim();
        }

        return artist;
    }

    public async Task RefreshOnceAsync(CancellationToken ct = default)
    {
        IReadOnlyList<RawMediaSessionSample> sessions;
        try
        {
            sessions = await _provider.ReadSessionsAsync(ct);
        }
        catch
        {
            return;
        }

        var next = SelectAppleMusicSnapshot(sessions, _utcNow());
        bool changed;
        lock (_lock)
        {
            changed = !Equals(_current, next);
            if (changed)
                _current = next;
        }

        if (changed)
        {
            try { MediaChanged?.Invoke(next); } catch { }
        }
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
        try
        {
            await _provider.InitializeAsync(ct);
        }
        catch
        {
            // Continue into resilient retry loop if GSMTC isn't ready yet
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshOnceAsync(ct);
                bool playing = CurrentSnapshot.Playing;
                TimeSpan delay = playing ? PlayingPollInterval : IdlePollInterval;
                await _wakeSignal.WaitAsync(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(IdlePollInterval, ct); } catch { break; }
            }
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            SignalWake();
            _workerTask?.Wait(TimeSpan.FromMilliseconds(400));
        }
        catch { }

        _provider.SessionStateInvalidated -= SignalWake;
        try { _provider.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _wakeSignal.Dispose(); } catch { }
    }
}

/// <summary>
/// Zero-NuGet native Windows Runtime (WinRT) COM interop provider for
/// Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.
/// Subscribes directly to GSMTC CurrentSessionChanged, SessionsChanged,
/// MediaPropertiesChanged, PlaybackInfoChanged, and TimelinePropertiesChanged events.
/// </summary>
internal sealed class WinRtGsmtcMediaProvider : IMediaSessionProvider
{
    private const int RO_INIT_MULTITHREADED = 1;
    private const int S_OK = 0;

    private const string ManagerClassName = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IID_IStream = new("0000000c-0000-0000-C000-000000000046");
    private static readonly Guid IID_IAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid IID_IAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IID_ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");

    // Exact WinRT parameterized TypedEventHandler IIDs from Windows.Media.winmd
    private static readonly Guid IID_CurrentSessionChangedHandler = new("228bd0ed-1fa2-5e9b-a6ec-42566173103b");
    private static readonly Guid IID_SessionsChangedHandler = new("2e2a8630-dc8c-530a-9746-bc984d4b029e");
    private static readonly Guid IID_MediaPropertiesChangedHandler = new("0f2ce2b7-afa7-5ed0-8cb6-8c40cf9b3a5f");
    private static readonly Guid IID_PlaybackInfoChangedHandler = new("2bdf1426-d41f-5896-897f-efc0b0fa7392");
    private static readonly Guid IID_TimelinePropertiesChangedHandler = new("e8bf62af-fac1-5fff-9053-0bf191ae777e");

    private readonly object _comLock = new();
    private IntPtr _managerPtr = IntPtr.Zero;
    private WinRtEventSink? _currentSessionSink;
    private WinRtEventSink? _sessionsChangedSink;
    private long _currentSessionToken;
    private long _sessionsChangedToken;

    // Active music session event subscriptions + cached decoded 72x72 album cover
    private IntPtr _trackedSessionPtr = IntPtr.Zero;
    private string _trackedSessionAppId = string.Empty;
    private WinRtEventSink? _mediaPropsSink;
    private WinRtEventSink? _playbackInfoSink;
    private WinRtEventSink? _timelineSink;
    private long _mediaPropsToken;
    private long _playbackInfoToken;
    private long _timelineToken;

    private string _cachedCoverKey = string.Empty;
    private int _cachedArtId;
    private int _cachedAccentRgb565;
    private byte[]? _cachedCoverRgb565;
    private bool _cachedCoverIsPlaceholder;
    private DateTime _coverTrackChangedUtc = DateTime.MinValue;
    private DateTime _coverRecheckUntilUtc = DateTime.MinValue;
    private volatile bool _mediaPropsInvalidated;
    private int _artIdCounter = 100;

    public event Action? SessionStateInvalidated;

    public async Task InitializeAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try { RoInitialize(RO_INIT_MULTITHREADED); } catch { }
        await EnsureManagerAsync(ct);
    }

    public async Task<IReadOnlyList<RawMediaSessionSample>> ReadSessionsAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return [];

        if (!await EnsureManagerAsync(ct))
            return [];

        IntPtr manager;
        lock (_comLock) manager = _managerPtr;
        if (manager == IntPtr.Zero)
            return [];

        var results = new List<RawMediaSessionSample>();
        IntPtr vectorPtr = IntPtr.Zero;
        IntPtr appleSessionCandidate = IntPtr.Zero;
        string appleCandidateAppId = string.Empty;

        try
        {
            // IGlobalSystemMediaTransportControlsSessionManager.GetSessions (vtable slot 7)
            var getSessions = GetVtableDelegate<GetOutPtrDelegate>(manager, 7);
            if (getSessions(manager, out vectorPtr) != S_OK || vectorPtr == IntPtr.Zero)
                return results;

            // IVectorView<T>.get_Size (slot 7), GetAt (slot 6)
            var getSize = GetVtableDelegate<GetUInt32Delegate>(vectorPtr, 7);
            if (getSize(vectorPtr, out uint count) != S_OK || count == 0)
            {
                ClearTrackedSessionEvents();
                return results;
            }

            var getAt = GetVtableDelegate<GetAtPtrDelegate>(vectorPtr, 6);
            uint safeCount = Math.Min(count, 32u);

            for (uint i = 0; i < safeCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                IntPtr sessionPtr = IntPtr.Zero;
                try
                {
                    if (getAt(vectorPtr, i, out sessionPtr) != S_OK || sessionPtr == IntPtr.Zero)
                        continue;

                    string appId = ReadHStringProperty(sessionPtr, 6);
                    if (string.IsNullOrWhiteSpace(appId))
                        continue;

                    bool isSupported = AppleMusicMediaService.IsSupportedMusicAppId(appId);
                    if (!isSupported)
                        continue;

                    // Keep a ref to subscribe native GSMTC session events
                    if (appleSessionCandidate == IntPtr.Zero)
                    {
                        Marshal.AddRef(sessionPtr);
                        appleSessionCandidate = sessionPtr;
                        appleCandidateAppId = appId;
                    }

                    bool isPlaying = false;
                    IntPtr playbackInfoPtr = IntPtr.Zero;
                    try
                    {
                        // GetPlaybackInfo (slot 9)
                        var getPlaybackInfo = GetVtableDelegate<GetOutPtrDelegate>(sessionPtr, 9);
                        if (getPlaybackInfo(sessionPtr, out playbackInfoPtr) == S_OK && playbackInfoPtr != IntPtr.Zero)
                        {
                            // IGlobalSystemMediaTransportControlsSessionPlaybackInfo.get_PlaybackStatus (slot 7)
                            var getStatus = GetVtableDelegate<GetInt32Delegate>(playbackInfoPtr, 7);
                            if (getStatus(playbackInfoPtr, out int status) == S_OK)
                                isPlaying = status == 4; // 4 = Playing
                        }
                    }
                    finally
                    {
                        SafeRelease(ref playbackInfoPtr);
                    }

                    TimeSpan position = TimeSpan.Zero;
                    TimeSpan duration = TimeSpan.Zero;
                    DateTimeOffset? lastUpdatedUtc = null;
                    IntPtr timelinePtr = IntPtr.Zero;
                    try
                    {
                        // GetTimelineProperties (slot 8)
                        var getTimeline = GetVtableDelegate<GetOutPtrDelegate>(sessionPtr, 8);
                        if (getTimeline(sessionPtr, out timelinePtr) == S_OK && timelinePtr != IntPtr.Zero)
                        {
                            var getEnd = GetVtableDelegate<GetInt64Delegate>(timelinePtr, 7);
                            var getPos = GetVtableDelegate<GetInt64Delegate>(timelinePtr, 10);
                            var getUpdated = GetVtableDelegate<GetInt64Delegate>(timelinePtr, 11);

                            if (getEnd(timelinePtr, out long endTicks) == S_OK && endTicks > 0)
                                duration = TimeSpan.FromTicks(endTicks);
                            if (getPos(timelinePtr, out long posTicks) == S_OK && posTicks >= 0)
                                position = TimeSpan.FromTicks(posTicks);
                            if (getUpdated(timelinePtr, out long fileTime) == S_OK && fileTime > 0)
                            {
                                try { lastUpdatedUtc = DateTimeOffset.FromFileTime(fileTime).ToUniversalTime(); }
                                catch { }
                            }
                        }
                    }
                    finally
                    {
                        SafeRelease(ref timelinePtr);
                    }

                    string title = string.Empty;
                    string artist = string.Empty;
                    string album = string.Empty;
                    int artId = 0;
                    int accentRgb565 = 0;
                    byte[]? coverRgb565 = null;
                    IntPtr mediaAsyncOp = IntPtr.Zero;
                    IntPtr mediaPropsPtr = IntPtr.Zero;
                    try
                    {
                        // TryGetMediaPropertiesAsync (slot 7)
                        var tryGetMedia = GetVtableDelegate<GetOutPtrDelegate>(sessionPtr, 7);
                        if (tryGetMedia(sessionPtr, out mediaAsyncOp) == S_OK && mediaAsyncOp != IntPtr.Zero)
                        {
                            mediaPropsPtr = await WaitAsyncOperationPtrResultAsync(mediaAsyncOp, ct);
                            if (mediaPropsPtr != IntPtr.Zero)
                            {
                                title = ReadHStringProperty(mediaPropsPtr, 6);        // get_Title
                                string albumArtist = ReadHStringProperty(mediaPropsPtr, 8); // get_AlbumArtist
                                artist = ReadHStringProperty(mediaPropsPtr, 9);       // get_Artist
                                album = ReadHStringProperty(mediaPropsPtr, 10);       // get_AlbumTitle
                                if (string.IsNullOrWhiteSpace(artist))
                                    artist = albumArtist;

                                string coverKey = $"{appId}|{title}|{artist}|{album}";
                                bool hasMeta = !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(artist);
                                bool trackChanged = !string.Equals(coverKey, _cachedCoverKey, StringComparison.Ordinal);
                                DateTime utcNow = DateTime.UtcNow;

                                if (trackChanged)
                                {
                                    _cachedCoverKey = coverKey;
                                    _cachedArtId = 0;
                                    _cachedAccentRgb565 = 0;
                                    _cachedCoverRgb565 = null;
                                    _cachedCoverIsPlaceholder = false;
                                    _coverTrackChangedUtc = utcNow;
                                    // Apple Music for Windows often publishes a generic white-note placeholder
                                    // for 0.3-3s before the real CDN artwork finishes downloading; re-check!
                                    _coverRecheckUntilUtc = utcNow.AddSeconds(10);
                                }

                                bool forceRecheck = _mediaPropsInvalidated;
                                _mediaPropsInvalidated = false;

                                bool shouldInspectThumb = hasMeta && (
                                    trackChanged ||
                                    forceRecheck ||
                                    _cachedCoverRgb565 == null ||
                                    _cachedCoverIsPlaceholder ||
                                    utcNow < _coverRecheckUntilUtc);

                                if (shouldInspectThumb)
                                {
                                    var decoded = await TryReadCoverArtRgb565Async(mediaPropsPtr, ct);
                                    if (decoded.CoverBytes != null)
                                    {
                                        bool isPlaceholder = IsLikelyPlaceholderCover(decoded.CoverBytes);
                                        bool sameAsCached = _cachedCoverRgb565 != null &&
                                            decoded.CoverBytes.AsSpan().SequenceEqual(_cachedCoverRgb565);

                                        if (isPlaceholder && (utcNow - _coverTrackChangedUtc).TotalSeconds < 3.5)
                                        {
                                            // Wait briefly for Apple Music to swap its generic music-note placeholder
                                            // with real artwork instead of wasting 1.4s streaming the placeholder.
                                            _cachedCoverIsPlaceholder = true;
                                            _coverRecheckUntilUtc = utcNow.AddSeconds(10);
                                        }
                                        else if (!sameAsCached)
                                        {
                                            _cachedArtId = Interlocked.Increment(ref _artIdCounter);
                                            _cachedAccentRgb565 = decoded.AccentRgb565;
                                            _cachedCoverRgb565 = decoded.CoverBytes;
                                            _cachedCoverIsPlaceholder = isPlaceholder;
                                            if (!isPlaceholder)
                                                _coverRecheckUntilUtc = utcNow.AddSeconds(2);
                                        }
                                    }
                                }

                                if (_cachedCoverRgb565 != null)
                                {
                                    artId = _cachedArtId;
                                    accentRgb565 = _cachedAccentRgb565;
                                    coverRgb565 = _cachedCoverRgb565;
                                }
                            }
                        }
                    }
                    finally
                    {
                        SafeRelease(ref mediaPropsPtr);
                        SafeRelease(ref mediaAsyncOp);
                    }

                    results.Add(new RawMediaSessionSample(
                        SourceAppUserModelId: appId,
                        IsPlaying: isPlaying,
                        Title: title,
                        Artist: artist,
                        AlbumTitle: album,
                        Position: position,
                        Duration: duration,
                        LastUpdatedUtc: lastUpdatedUtc,
                        ArtId: artId,
                        AccentRgb565: accentRgb565,
                        CoverRgb565: coverRgb565));
                }
                finally
                {
                    SafeRelease(ref sessionPtr);
                }
            }

            if (appleSessionCandidate != IntPtr.Zero)
                AttachTrackedSessionEvents(appleSessionCandidate, appleCandidateAppId);
            else
                ClearTrackedSessionEvents();
        }
        finally
        {
            SafeRelease(ref appleSessionCandidate);
            SafeRelease(ref vectorPtr);
        }

        return results;
    }

    private async Task<bool> EnsureManagerAsync(CancellationToken ct)
    {
        lock (_comLock)
        {
            if (_managerPtr != IntPtr.Zero)
                return true;
        }

        IntPtr hClass = IntPtr.Zero;
        IntPtr staticsPtr = IntPtr.Zero;
        IntPtr asyncOpPtr = IntPtr.Zero;
        IntPtr mgrPtr = IntPtr.Zero;

        try
        {
            if (WindowsCreateString(ManagerClassName, ManagerClassName.Length, out hClass) != S_OK || hClass == IntPtr.Zero)
                return false;

            Guid staticsIid = IID_ManagerStatics;
            if (RoGetActivationFactory(hClass, ref staticsIid, out staticsPtr) != S_OK || staticsPtr == IntPtr.Zero)
                return false;

            // IGlobalSystemMediaTransportControlsSessionManagerStatics.RequestAsync (slot 6)
            var requestAsync = GetVtableDelegate<GetOutPtrDelegate>(staticsPtr, 6);
            if (requestAsync(staticsPtr, out asyncOpPtr) != S_OK || asyncOpPtr == IntPtr.Zero)
                return false;

            mgrPtr = await WaitAsyncOperationPtrResultAsync(asyncOpPtr, ct);
            if (mgrPtr == IntPtr.Zero)
                return false;

            lock (_comLock)
            {
                if (_managerPtr != IntPtr.Zero)
                {
                    SafeRelease(ref mgrPtr);
                    return true;
                }

                _managerPtr = mgrPtr;
                mgrPtr = IntPtr.Zero;

                // Subscribe manager-level GSMTC events (CurrentSessionChanged slot 8, SessionsChanged slot 10)
                _currentSessionSink = new WinRtEventSink(IID_CurrentSessionChangedHandler, OnNativeEventFired);
                var addCur = GetVtableDelegate<AddEventHandlerDelegate>(_managerPtr, 8);
                if (addCur(_managerPtr, _currentSessionSink.ComPointer, out _currentSessionToken) != S_OK)
                    _currentSessionToken = 0;

                _sessionsChangedSink = new WinRtEventSink(IID_SessionsChangedHandler, OnNativeEventFired);
                var addSess = GetVtableDelegate<AddEventHandlerDelegate>(_managerPtr, 10);
                if (addSess(_managerPtr, _sessionsChangedSink.ComPointer, out _sessionsChangedToken) != S_OK)
                    _sessionsChangedToken = 0;
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(ref mgrPtr);
            SafeRelease(ref asyncOpPtr);
            SafeRelease(ref staticsPtr);
            if (hClass != IntPtr.Zero) WindowsDeleteString(hClass);
        }
    }

    private void AttachTrackedSessionEvents(IntPtr sessionPtr, string appId)
    {
        lock (_comLock)
        {
            if (_trackedSessionPtr == sessionPtr && string.Equals(_trackedSessionAppId, appId, StringComparison.Ordinal))
                return;

            ClearTrackedSessionEventsLocked();

            Marshal.AddRef(sessionPtr);
            _trackedSessionPtr = sessionPtr;
            _trackedSessionAppId = appId;

            try
            {
                // TimelinePropertiesChanged (slot 25), PlaybackInfoChanged (slot 27), MediaPropertiesChanged (slot 29)
                _timelineSink = new WinRtEventSink(IID_TimelinePropertiesChangedHandler, OnNativeEventFired);
                var addTimeline = GetVtableDelegate<AddEventHandlerDelegate>(_trackedSessionPtr, 25);
                if (addTimeline(_trackedSessionPtr, _timelineSink.ComPointer, out _timelineToken) != S_OK)
                    _timelineToken = 0;

                _playbackInfoSink = new WinRtEventSink(IID_PlaybackInfoChangedHandler, OnNativeEventFired);
                var addPlayback = GetVtableDelegate<AddEventHandlerDelegate>(_trackedSessionPtr, 27);
                if (addPlayback(_trackedSessionPtr, _playbackInfoSink.ComPointer, out _playbackInfoToken) != S_OK)
                    _playbackInfoToken = 0;

                _mediaPropsSink = new WinRtEventSink(IID_MediaPropertiesChangedHandler, OnMediaPropsChangedFired);
                var addMedia = GetVtableDelegate<AddEventHandlerDelegate>(_trackedSessionPtr, 29);
                if (addMedia(_trackedSessionPtr, _mediaPropsSink.ComPointer, out _mediaPropsToken) != S_OK)
                    _mediaPropsToken = 0;
            }
            catch { }
        }
    }

    private void ClearTrackedSessionEvents()
    {
        lock (_comLock) ClearTrackedSessionEventsLocked();
    }

    private void ClearTrackedSessionEventsLocked()
    {
        if (_trackedSessionPtr != IntPtr.Zero)
        {
            try
            {
                if (_timelineToken != 0)
                    GetVtableDelegate<RemoveEventHandlerDelegate>(_trackedSessionPtr, 26)(_trackedSessionPtr, _timelineToken);
                if (_playbackInfoToken != 0)
                    GetVtableDelegate<RemoveEventHandlerDelegate>(_trackedSessionPtr, 28)(_trackedSessionPtr, _playbackInfoToken);
                if (_mediaPropsToken != 0)
                    GetVtableDelegate<RemoveEventHandlerDelegate>(_trackedSessionPtr, 30)(_trackedSessionPtr, _mediaPropsToken);
            }
            catch { }

            SafeRelease(ref _trackedSessionPtr);
        }

        _timelineToken = 0;
        _playbackInfoToken = 0;
        _mediaPropsToken = 0;
        _trackedSessionAppId = string.Empty;

        _timelineSink?.Dispose(); _timelineSink = null;
        _playbackInfoSink?.Dispose(); _playbackInfoSink = null;
        _mediaPropsSink?.Dispose(); _mediaPropsSink = null;
    }

    private void OnNativeEventFired()
    {
        try { SessionStateInvalidated?.Invoke(); } catch { }
    }

    private void OnMediaPropsChangedFired()
    {
        _mediaPropsInvalidated = true;
        try { SessionStateInvalidated?.Invoke(); } catch { }
    }

    /// <summary>
    /// Detects Apple Music / iTunes generic monochrome loading placeholder (flat dark-gray box
    /// with a centered gray/white music note icon) before CDN artwork finishes downloading.
    /// Real monochrome photography has rich tonal variance across bins; placeholders sit in 2 flat bins.
    /// </summary>
    private static bool IsLikelyPlaceholderCover(byte[] coverRgb565)
    {
        if (coverRgb565.Length < MediaPlaybackSnapshot.CoverByteCount)
            return true;

        int pixelCount = MediaPlaybackSnapshot.CoverSize * MediaPlaybackSnapshot.CoverSize;
        int saturated = 0;
        Span<int> lumaBins = stackalloc int[16];
        int borderMinLuma = 255;
        int borderMaxLuma = 0;

        for (int i = 0; i < pixelCount; i++)
        {
            ushort c = (ushort)(coverRgb565[i * 2] | (coverRgb565[i * 2 + 1] << 8));
            int r = ((c >> 11) & 0x1F) << 3;
            int g = ((c >> 5) & 0x3F) << 2;
            int b = (c & 0x1F) << 3;

            int maxC = Math.Max(r, Math.Max(g, b));
            int minC = Math.Min(r, Math.Min(g, b));
            if (maxC - minC > 26)
                saturated++;

            int luma = (r * 3 + g * 6 + b) / 10;
            lumaBins[Math.Clamp(luma >> 4, 0, 15)]++;

            int y = i / MediaPlaybackSnapshot.CoverSize;
            int x = i % MediaPlaybackSnapshot.CoverSize;
            if (x < 4 || x >= MediaPlaybackSnapshot.CoverSize - 4 || y < 4 || y >= MediaPlaybackSnapshot.CoverSize - 4)
            {
                if (luma < borderMinLuma) borderMinLuma = luma;
                if (luma > borderMaxLuma) borderMaxLuma = luma;
            }
        }

        // Any real colored album cover immediately fails the saturation gate
        if (saturated > pixelCount / 50) // > 2% colored pixels
            return false;

        // Check if >= 86% of pixels sit in just 2 flat brightness levels AND border is completely flat
        int top1 = 0, top2 = 0;
        for (int b = 0; b < 16; b++)
        {
            int cnt = lumaBins[b];
            if (cnt > top1) { top2 = top1; top1 = cnt; }
            else if (cnt > top2) { top2 = cnt; }
        }

        bool twoToneFlat = (top1 + top2) >= (pixelCount * 86) / 100;
        bool uniformBorder = (borderMaxLuma - borderMinLuma) <= 20;
        return twoToneFlat && uniformBorder;
    }

    private static async Task<IntPtr> WaitAsyncOperationPtrResultAsync(IntPtr asyncOpPtr, CancellationToken ct)
    {
        IntPtr asyncInfoPtr = IntPtr.Zero;
        try
        {
            Guid asyncInfoIid = IID_IAsyncInfo;
            if (Marshal.QueryInterface(asyncOpPtr, in asyncInfoIid, out asyncInfoPtr) != S_OK || asyncInfoPtr == IntPtr.Zero)
                return IntPtr.Zero;

            var getStatus = GetVtableDelegate<GetInt32Delegate>(asyncInfoPtr, 7);
            DateTime deadline = DateTime.UtcNow.AddSeconds(2.5);

            while (DateTime.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (getStatus(asyncInfoPtr, out int status) != S_OK)
                    return IntPtr.Zero;

                if (status == 1) // Completed
                {
                    var getResults = GetVtableDelegate<GetOutPtrDelegate>(asyncOpPtr, 8);
                    return getResults(asyncOpPtr, out IntPtr resultPtr) == S_OK ? resultPtr : IntPtr.Zero;
                }

                if (status == 2 || status == 3) // Canceled or Error
                    return IntPtr.Zero;

                await Task.Delay(12, ct);
            }

            return IntPtr.Zero;
        }
        finally
        {
            SafeRelease(ref asyncInfoPtr);
        }
    }

    private static async Task<(byte[]? CoverBytes, int AccentRgb565)> TryReadCoverArtRgb565Async(
        IntPtr mediaPropsPtr,
        CancellationToken ct)
    {
        IntPtr thumbRefPtr = IntPtr.Zero;
        IntPtr openAsyncOp = IntPtr.Zero;
        IntPtr winrtStreamPtr = IntPtr.Zero;
        IntPtr comStreamPtr = IntPtr.Zero;

        try
        {
            // IGlobalSystemMediaTransportControlsSessionMediaProperties.get_Thumbnail (slot 15)
            var getThumb = GetVtableDelegate<GetOutPtrDelegate>(mediaPropsPtr, 15);
            if (getThumb(mediaPropsPtr, out thumbRefPtr) != S_OK || thumbRefPtr == IntPtr.Zero)
                return (null, 0);

            // IRandomAccessStreamReference.OpenReadAsync (slot 6)
            var openRead = GetVtableDelegate<GetOutPtrDelegate>(thumbRefPtr, 6);
            if (openRead(thumbRefPtr, out openAsyncOp) != S_OK || openAsyncOp == IntPtr.Zero)
                return (null, 0);

            winrtStreamPtr = await WaitAsyncOperationPtrResultAsync(openAsyncOp, ct);
            if (winrtStreamPtr == IntPtr.Zero)
                return (null, 0);

            Guid streamIid = IID_IStream;
            if (CreateStreamOverRandomAccessStream(winrtStreamPtr, ref streamIid, out comStreamPtr) != S_OK || comStreamPtr == IntPtr.Zero)
                return (null, 0);

            // Read raw PNG/JPEG bytes from COM IStream::Read (slot 3), capped at 2 MB
            var readFn = GetVtableDelegate<IStreamReadDelegate>(comStreamPtr, 3);
            using var ms = new MemoryStream(32768);
            const int chunkSize = 16384;
            const int maxBytes = 2 * 1024 * 1024;
            byte[] buf = new byte[chunkSize];

            while (ms.Length < maxBytes)
            {
                ct.ThrowIfCancellationRequested();
                int hr = readFn(comStreamPtr, buf, chunkSize, out int bytesRead);
                if (hr < 0 || bytesRead <= 0)
                    break;
                ms.Write(buf, 0, bytesRead);
                if (bytesRead < chunkSize)
                    break;
            }

            if (ms.Length < 64)
                return (null, 0);

            ms.Position = 0;
            return DecodeCoverToRgb565(ms);
        }
        catch
        {
            return (null, 0);
        }
        finally
        {
            SafeRelease(ref comStreamPtr);
            SafeRelease(ref winrtStreamPtr);
            SafeRelease(ref openAsyncOp);
            SafeRelease(ref thumbRefPtr);
        }
    }

    private static (byte[]? CoverBytes, int AccentRgb565) DecodeCoverToRgb565(Stream imageStream)
    {
        try
        {
            var decoder = BitmapDecoder.Create(
                imageStream,
                BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
                return (null, 0);

            BitmapSource frame = decoder.Frames[0];
            int srcW = frame.PixelWidth;
            int srcH = frame.PixelHeight;
            if (srcW <= 0 || srcH <= 0)
                return (null, 0);

            // Center-square crop so non-square artwork fills the 72x72 cover cleanly
            if (srcW != srcH)
            {
                int side = Math.Min(srcW, srcH);
                int cx = (srcW - side) / 2;
                int cy = (srcH - side) / 2;
                frame = new CroppedBitmap(frame, new Int32Rect(cx, cy, side, side));
            }

            const int targetSize = MediaPlaybackSnapshot.CoverSize;
            double scale = (double)targetSize / frame.PixelWidth;
            var scaled = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            var rgb24 = new FormatConvertedBitmap(scaled, PixelFormats.Rgb24, null, 0);

            int stride = targetSize * 3;
            byte[] rgb = new byte[stride * targetSize];
            int copyW = Math.Min(targetSize, rgb24.PixelWidth);
            int copyH = Math.Min(targetSize, rgb24.PixelHeight);
            rgb24.CopyPixels(new Int32Rect(0, 0, copyW, copyH), rgb, stride, 0);

            byte[] outRgb565 = new byte[MediaPlaybackSnapshot.CoverByteCount];
            long sumR = 0, sumG = 0, sumB = 0, weightSum = 0;

            for (int y = 0; y < targetSize; y++)
            {
                int rowRgb = y * stride;
                int rowOut = y * targetSize * 2;
                for (int x = 0; x < targetSize; x++)
                {
                    byte r = rgb[rowRgb + x * 3];
                    byte g = rgb[rowRgb + x * 3 + 1];
                    byte b = rgb[rowRgb + x * 3 + 2];

                    ushort c565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    outRgb565[rowOut + x * 2] = (byte)(c565 & 0xFF);
                    outRgb565[rowOut + x * 2 + 1] = (byte)(c565 >> 8);

                    // Accumulate saturated vibrant pixels for Spotify/Apple Music-style dynamic accent color
                    int maxC = Math.Max(r, Math.Max(g, b));
                    int minC = Math.Min(r, Math.Min(g, b));
                    int sat = maxC - minC;
                    if (maxC > 75 && sat > 35)
                    {
                        int w = 1 + (sat >> 4);
                        sumR += r * w;
                        sumG += g * w;
                        sumB += b * w;
                        weightSum += w;
                    }
                }
            }

            int accent565 = 0;
            if (weightSum > 0)
            {
                int ar = Math.Clamp((int)(sumR / weightSum), 60, 255);
                int ag = Math.Clamp((int)(sumG / weightSum), 60, 255);
                int ab = Math.Clamp((int)(sumB / weightSum), 60, 255);
                // Ensure accent stays bright enough on dark Discord Gray background
                int peak = Math.Max(ar, Math.Max(ag, ab));
                if (peak < 180 && peak > 0)
                {
                    double boost = 200.0 / peak;
                    ar = Math.Min(255, (int)(ar * boost));
                    ag = Math.Min(255, (int)(ag * boost));
                    ab = Math.Min(255, (int)(ab * boost));
                }
                accent565 = ((ar & 0xF8) << 8) | ((ag & 0xFC) << 3) | (ab >> 3);
            }

            return (outRgb565, accent565);
        }
        catch
        {
            return (null, 0);
        }
    }

    private static string ReadHStringProperty(IntPtr comPtr, int vtableSlot)
    {
        IntPtr hstr = IntPtr.Zero;
        try
        {
            var getter = GetVtableDelegate<GetOutPtrDelegate>(comPtr, vtableSlot);
            if (getter(comPtr, out hstr) != S_OK || hstr == IntPtr.Zero)
                return string.Empty;

            IntPtr buf = WindowsGetStringRawBuffer(hstr, out uint len);
            if (buf == IntPtr.Zero || len == 0)
                return string.Empty;

            return Marshal.PtrToStringUni(buf, (int)len) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (hstr != IntPtr.Zero)
                try { WindowsDeleteString(hstr); } catch { }
        }
    }

    private static T GetVtableDelegate<T>(IntPtr comPtr, int slot) where T : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
    }

    private static void SafeRelease(ref IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            try { Marshal.Release(ptr); } catch { }
            ptr = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        lock (_comLock)
        {
            ClearTrackedSessionEventsLocked();

            if (_managerPtr != IntPtr.Zero)
            {
                try
                {
                    if (_currentSessionToken != 0)
                        GetVtableDelegate<RemoveEventHandlerDelegate>(_managerPtr, 9)(_managerPtr, _currentSessionToken);
                    if (_sessionsChangedToken != 0)
                        GetVtableDelegate<RemoveEventHandlerDelegate>(_managerPtr, 11)(_managerPtr, _sessionsChangedToken);
                }
                catch { }

                SafeRelease(ref _managerPtr);
            }

            _currentSessionToken = 0;
            _sessionsChangedToken = 0;
            _currentSessionSink?.Dispose(); _currentSessionSink = null;
            _sessionsChangedSink?.Dispose(); _sessionsChangedSink = null;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetOutPtrDelegate(IntPtr thisPtr, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt32Delegate(IntPtr thisPtr, out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUInt32Delegate(IntPtr thisPtr, out uint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt64Delegate(IntPtr thisPtr, out long value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAtPtrDelegate(IntPtr thisPtr, uint index, out IntPtr item);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AddEventHandlerDelegate(IntPtr thisPtr, IntPtr handler, out long token);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RemoveEventHandlerDelegate(IntPtr thisPtr, long token);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int IStreamReadDelegate(
        IntPtr thisPtr,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] pv,
        int cb,
        out int pcbRead);

    [DllImport("shcore.dll", PreserveSig = true)]
    private static extern int CreateStreamOverRandomAccessStream(
        IntPtr randomAccessStream,
        ref Guid riid,
        out IntPtr ppv);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    /// <summary>
    /// Minimal agile COM vtable implementation for WinRT TypedEventHandler&lt;TSender, TArgs&gt;.
    /// </summary>
    private sealed class WinRtEventSink : IDisposable
    {
        private const int E_NOINTERFACE = unchecked((int)0x80004002);

        private readonly Guid _handlerIid;
        private readonly Action _callback;

        // Keep delegates rooted as instance fields so GC never collects thunks while COM holds the pointer
        private readonly QueryInterfaceDelegate _qi;
        private readonly AddRefDelegate _addRef;
        private readonly ReleaseDelegate _release;
        private readonly InvokeDelegate _invoke;

        private IntPtr _vtablePtr;
        private IntPtr _objectPtr;
        private int _refCount = 1;
        private bool _disposed;

        public IntPtr ComPointer => _objectPtr;

        public WinRtEventSink(Guid handlerIid, Action callback)
        {
            _handlerIid = handlerIid;
            _callback = callback;

            _qi = QueryInterface;
            _addRef = AddRef;
            _release = Release;
            _invoke = Invoke;

            _vtablePtr = Marshal.AllocHGlobal(IntPtr.Size * 4);
            Marshal.WriteIntPtr(_vtablePtr, 0 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_qi));
            Marshal.WriteIntPtr(_vtablePtr, 1 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_addRef));
            Marshal.WriteIntPtr(_vtablePtr, 2 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_release));
            Marshal.WriteIntPtr(_vtablePtr, 3 * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(_invoke));

            _objectPtr = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(_objectPtr, _vtablePtr);
        }

        private int QueryInterface(IntPtr thisPtr, ref Guid riid, out IntPtr ppv)
        {
            if (riid == IID_IUnknown || riid == IID_IAgileObject || riid == _handlerIid)
            {
                AddRef(thisPtr);
                ppv = thisPtr;
                return S_OK;
            }
            ppv = IntPtr.Zero;
            return E_NOINTERFACE;
        }

        private uint AddRef(IntPtr thisPtr) => (uint)Interlocked.Increment(ref _refCount);

        private uint Release(IntPtr thisPtr) => (uint)Math.Max(0, Interlocked.Decrement(ref _refCount));

        private int Invoke(IntPtr thisPtr, IntPtr sender, IntPtr args)
        {
            if (!_disposed)
            {
                try { _callback(); } catch { }
            }
            return S_OK;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_objectPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_objectPtr);
                _objectPtr = IntPtr.Zero;
            }
            if (_vtablePtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_vtablePtr);
                _vtablePtr = IntPtr.Zero;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceDelegate(IntPtr thisPtr, ref Guid riid, out IntPtr ppv);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint AddRefDelegate(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint ReleaseDelegate(IntPtr thisPtr);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int InvokeDelegate(IntPtr thisPtr, IntPtr sender, IntPtr args);
    }
}
