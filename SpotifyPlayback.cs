using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;

internal sealed class SpotifyPlayback : IDisposable
{
    private readonly AutoResetEvent changed = new AutoResetEvent(false);
    private volatile Track current;

    internal WaitHandle Changed { get { return changed; } }
    internal Track Current { get { return current; } }

    internal void Monitor(WaitHandle stop)
    {
        var clock = Stopwatch.StartNew();
        GlobalSystemMediaTransportControlsSessionManager manager = null;
        long lastTrackAt = 0;

        while (!stop.WaitOne(0))
        {
            Track track = null;
            try
            {
                if (manager == null)
                    manager = ReadResult(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                track = ReadTrack(manager);
            }
            catch (COMException) { manager = null; }
            catch (InvalidOperationException) { manager = null; }
            catch (OperationCanceledException) { manager = null; }
            catch (TimeoutException) { manager = null; }

            if (track != null) lastTrackAt = clock.ElapsedMilliseconds;
            // Spotify can briefly publish an empty or inactive session between songs.
            if (track == null && clock.ElapsedMilliseconds - lastTrackAt < 1400)
                track = current;

            if (!Track.Same(current, track))
            {
                current = track;
                changed.Set();
            }

            stop.WaitOne(450);
        }
    }

    private static Track ReadTrack(GlobalSystemMediaTransportControlsSessionManager manager)
    {
        foreach (var session in manager.GetSessions())
        {
            string appId = session.SourceAppUserModelId;
            if (string.IsNullOrEmpty(appId)) continue;
            if (!appId.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase) &&
                !appId.Equals("Spotify", StringComparison.OrdinalIgnoreCase) &&
                !appId.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase) &&
                !appId.EndsWith("\\Spotify.exe", StringComparison.OrdinalIgnoreCase))
                continue;

            var playback = session.GetPlaybackInfo();
            if (playback == null || playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                continue;

            var properties = ReadResult(session.TryGetMediaPropertiesAsync());
            if (properties != null && !string.IsNullOrWhiteSpace(properties.Title))
                return new Track(properties.Title, properties.Artist);
        }
        return null;
    }

    private static T ReadResult<T>(IAsyncOperation<T> operation)
    {
        // The inbox .NET Framework projects WinRT, so the app can ship as a single EXE.
        var info = (IAsyncInfo)operation;
        var timer = Stopwatch.StartNew();
        while (info.Status == AsyncStatus.Started)
        {
            if (timer.ElapsedMilliseconds >= 1500)
            {
                info.Cancel();
                throw new TimeoutException();
            }
            Thread.Sleep(10);
        }

        try { return operation.GetResults(); }
        finally { info.Close(); }
    }

    public void Dispose() { changed.Dispose(); }
}
