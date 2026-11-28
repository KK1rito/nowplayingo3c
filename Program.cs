using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle(Program.AppName)]
[assembly: AssemblyProduct(Program.AppName)]
[assembly: AssemblyDescription("A Windows now-playing display for the SayoDevice O3C.")]

internal static class Program
{
    internal const string AppName = "Now Playing O3C";
    private const int DisplayFrameIntervalMs = 40;
    private const string WaitingForTrack = "Waiting for a track in the Spotify desktop app…";

    [STAThread]
    private static void Main()
    {
        bool firstInstance;
        using (var instance = new Mutex(true, "Local\\NowPlayingO3C", out firstInstance))
        {
            if (!firstInstance) return;

            Application.EnableVisualStyles();
            RunInTray();
        }
    }

    private static void RunInTray()
    {
        using (var stop = new ManualResetEvent(false))
        using (var spotify = new SpotifyPlayback())
        using (var context = new ApplicationContext())
        using (var menu = new ContextMenuStrip())
        using (var icon = new NotifyIcon())
        {
            string status = WaitingForTrack;
            var statusItem = menu.Items.Add(status);
            statusItem.Enabled = false;
            menu.Opening += (sender, args) => statusItem.Text = Volatile.Read(ref status);
            menu.Items.Add("Exit " + AppName, null, (sender, args) => context.ExitThread());

            icon.Icon = SystemIcons.Application;
            icon.Text = AppName;
            icon.ContextMenuStrip = menu;
            icon.Visible = true;

            var monitor = new Thread(() => spotify.Monitor(stop)) { IsBackground = true };
            var render = new Thread(() =>
            {
                try { Run(stop, spotify, ref status); }
                catch (Exception error)
                {
                    Volatile.Write(ref status, AppName + " encountered an error. " + error.Message);
                    stop.Set();
                }
            }) { IsBackground = true };
            monitor.Start();
            render.Start();
            try
            {
                Application.Run(context);
            }
            finally
            {
                icon.Visible = false;
                stop.Set();
                render.Join();
                monitor.Join();
            }
        }
    }

    private static void Run(WaitHandle stop, SpotifyPlayback spotify, ref string status)
    {
        var clock = Stopwatch.StartNew();
        var wake = new[] { stop, spotify.Changed };
        SayoDisplay display = null;
        Track track = null;
        TextScreen screen = null;
        long nextConnect = 0;
        long nextFrame = 0;
        long trackStart = 0;

        try
        {
            while (!stop.WaitOne(0))
            {
                long now = clock.ElapsedMilliseconds;
                Track current = spotify.Current;
                if (!Track.Same(track, current))
                {
                    track = current;
                    trackStart = now;
                    nextFrame = 0;
                    if (screen != null) screen.SetTrack(track);
                }
                if (track == null)
                {
                    Report(ref status, WaitingForTrack);
                    WaitHandle.WaitAny(wake);
                    continue;
                }

                if (now >= nextFrame && (display != null || now >= nextConnect))
                {
                    try
                    {
                        if (display == null)
                        {
                            display = SayoDisplay.Open();
                            screen = new TextScreen(display.Width, display.Height);
                            screen.SetTrack(track);
                            trackStart = clock.ElapsedMilliseconds;
                        }
                        // The firmware uses the incoming frames to keep the live screen selected.
                        long frameStart = clock.ElapsedMilliseconds;
                        display.Send(screen.Render(frameStart - trackStart));
                        Report(ref status, "Showing the current track on the O3C.");
                        nextFrame = frameStart + DisplayFrameIntervalMs;
                    }
                    catch (IOException error)
                    {
                        if (screen != null) screen.Dispose();
                        if (display != null) display.Dispose();
                        screen = null;
                        display = null;
                        Report(ref status, error.Message);
                        nextConnect = clock.ElapsedMilliseconds + 2500;
                    }
                }

                long next = display == null ? Math.Max(nextFrame, nextConnect) : nextFrame;
                WaitHandle.WaitAny(wake, (int)Math.Max(0, next - clock.ElapsedMilliseconds));
            }
        }
        finally
        {
            if (screen != null) screen.Dispose();
            if (display != null) display.Dispose();
        }
    }

    private static void Report(ref string previous, string message)
    {
        if (previous != message) Volatile.Write(ref previous, message);
    }
}

internal sealed class Track
{
    internal readonly string Title;
    internal readonly string Artist;

    internal Track(string title, string artist)
    {
        Title = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
        Artist = (artist ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    internal static bool Same(Track left, Track right)
    {
        return left == right || (left != null && right != null && left.Title == right.Title && left.Artist == right.Artist);
    }
}
