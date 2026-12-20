using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace SMSModForge.Tests;

/// <summary>
/// Runs the real MainWindow on a real dispatcher, on the run's own desktop
/// (<see cref="TestDesktop"/>) where nobody can see it or lose focus to it.
/// <para/>
/// The rest of the suite drives view models, which is enough for almost
/// everything and costs nothing. It was not enough for the tab that switches by
/// itself: the view model's SelectedTabIndex never moves, so whatever writes the
/// tab lives in the view — in a binding, in focus, in the TabControl's own
/// selection logic — and none of that exists until a window does.
/// <para/>
/// One Application per process is a WPF rule, so the harness keeps a single STA
/// thread and hands work to it. Tests already run one at a time (see
/// Parallelism.cs), so there is nothing to contend with.
/// </summary>
internal static class WindowHarness
{
    private static Dispatcher? _dispatcher;
    private static Exception? _startFailure;
    private static readonly object Gate = new();

    /// <summary>The STA thread's dispatcher, starting the thread on first use.</summary>
    private static Dispatcher Ui
    {
        get
        {
            lock (Gate)
            {
                if (_dispatcher != null) return _dispatcher;
                if (_startFailure != null)
                    throw new InvalidOperationException(_startFailure.Message, _startFailure);

                var ready = new ManualResetEventSlim();
                var thread = new Thread(() =>
                {
                    // First of all: a thread belongs to the desktop of its
                    // first window, and every window here must be on the
                    // run's own, never on the author's. If it cannot be, no
                    // window is made at all and every window test says why.
                    try { TestDesktop.Enter(); }
                    catch (Exception e)
                    {
                        _startFailure = e;
                        ready.Set();
                        return;
                    }

                    // Before anything else, and before any window exists: this
                    // is what keeps the harness from writing over the pane
                    // layout, prompting about unsaved changes, and filling the
                    // tab-change log with its own noise, on the machine of
                    // whoever ran the tests.
                    SMSModForge.Services.TestMode.Active = true;

                    // Resources next: MainWindow's DynamicResource theme brushes
                    // and every StaticResource style live in App.xaml, and a
                    // window built without them throws on the first lookup.
                    var app = new SMSModForge.App();
                    app.InitializeComponent();

                    // The theme the run is in (1.8.0): the window tests run a
                    // second time with an EX theme on, whose templates are its
                    // own (Tools/Testing/run-tests.ps1 -WithEx). Unset, the
                    // App.xaml defaults - Normal, Light - as always.
                    string? theme = Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_THEME");
                    if (!string.IsNullOrWhiteSpace(theme))
                        SMSModForge.Services.ThemeManager.Apply(SMSModForge.Services.ThemeManager.All.First(
                            t => string.Equals(t.Name, theme, StringComparison.OrdinalIgnoreCase)));

                    // What draws the previews in this run (1.10.0): the suite's own default is the
                    // processor (PreviewRendererManager under TestMode), so the place preview's
                    // scene drawn by the graphics card would go untested by every window test.
                    // SMSMODFORGE_TEST_RENDERER=Card runs them on the card.
                    string? renderer = Environment.GetEnvironmentVariable("SMSMODFORGE_TEST_RENDERER");
                    if (!string.IsNullOrWhiteSpace(renderer))
                        SMSModForge.Services.PreviewRendererManager.Apply(SMSModForge.Services.PreviewRendererManager.All.First(
                            r => string.Equals(r.Name, renderer, StringComparison.OrdinalIgnoreCase)));

                    _dispatcher = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                })
                {
                    IsBackground = true,   // never hold the test run open
                };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait(TimeSpan.FromSeconds(30));
                if (_startFailure != null)
                    throw new InvalidOperationException(_startFailure.Message, _startFailure);

                // Shut the UI thread down properly when the run ends, rather
                // than letting the process take a background thread down with
                // WPF halfway through its deferred binding cleanup - which
                // threw inside DataBindEngine.DoCleanup at exit, now and then,
                // in short runs that ended on a window, and printed as an
                // unhandled exception after every test had passed.
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    try
                    {
                        _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Normal);
                        thread.Join(TimeSpan.FromSeconds(5));
                    }
                    catch { /* the run is over either way */ }
                };
                return _dispatcher!;
            }
        }
    }

    private static readonly System.Collections.Generic.List<WeakReference> Closed = new();

    /// <summary>How many of the windows this run has closed are still in memory, once everything that can be let go has been.</summary>
    public static int ClosedAndAlive()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Ui.Invoke(Pump);   // WPF's own clearing up is work for its thread
        }
        GC.Collect();
        lock (Closed) return Closed.Count(r => r.IsAlive);
    }

    /// <summary>Run <paramref name="body"/> on the UI thread and rethrow whatever
    /// it threw on this one, so a failure reads as an ordinary test failure.</summary>
    public static void Run(Action<MainWindow> body)
    {
        Exception? failure = null;
        Ui.Invoke(() =>
        {
            MainWindow? window = null;
            try
            {
                window = new MainWindow
                {
                    // Asked to activate, as a real one is: on the run's own
                    // desktop that can take nobody's foreground, and the
                    // window still gets the keyboard focus a tab control's
                    // selection logic leans on - a harness without it cannot
                    // see a focus-driven jump.
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    ShowInTaskbar = false,
                    Left = -32000,
                    Top = -32000,
                };
                window.Show();
                window.Activate();
                Pump();
                body(window);
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                try { window?.Close(); } catch { /* closing is not the test */ }
                if (window != null) lock (Closed) Closed.Add(new WeakReference(window));
            }
        }, DispatcherPriority.Normal);

        if (failure != null)
            throw new Exception("in the window: " + failure.Message, failure);
    }

    /// <summary>
    /// <see cref="Pump"/>, then the editor left idle until what it does at idle is done - the places' pictures and
    /// the dialogues' speakers behind their rows (View.PlaceArt, View.DialogueBusts, 2.0.0), the characters' pictures (View.Controls.BustThumb), drawn a few at a time
    /// while nothing else is waiting: what a person sees after a moment. Pump alone never reaches idle, so a test that does not ask never sees them drawn.
    /// </summary>
    public static void Idle()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int still = 0, last = -1;
        while (clock.Elapsed < TimeSpan.FromSeconds(30) && still < 3)
        {
            Pump();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.SystemIdle);
            Dispatcher.PushFrame(frame);
            int now = SMSModForge.View.PlaceArt.DrawnCount + SMSModForge.View.DialogueBusts.DrawnCount
                      + SMSModForge.View.Controls.BustThumb.ShownCount;
            // The rows' pictures in the Characters list are cut off the window's thread (View/Controls/BustThumb).
            still = now == last && SMSModForge.View.Controls.BustThumb.Pending == 0 ? still + 1 : 0;
            last = now;
        }
    }

    /// <summary>Let everything queued run: layout, bindings, container
    /// generation, and the Input-priority work the editor defers.</summary>
    public static void Pump()
    {
        foreach (var priority in new[]
                 {
                     DispatcherPriority.Render,
                     DispatcherPriority.Loaded,
                     DispatcherPriority.Input,
                     DispatcherPriority.Background,
                 })
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                new Action(() => frame.Continue = false), priority);
            Dispatcher.PushFrame(frame);
        }
        // Work the editor does on threads of its own (1.10.0) - the speller's answers, the previews' pictures - back
        // before a test reads what it gives, as a person waits a moment for the picture.
        var until = DateTime.UtcNow.AddSeconds(10);
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Elsewhere() && DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.Background);
            Dispatcher.PushFrame(frame);
            if (Elsewhere()) System.Threading.Thread.Sleep(5);
        }
        ElsewhereMs += waited.ElapsedMilliseconds;
        if (Elsewhere()) { ElsewhereCapped++; ElsewhereLast = OnThreadsOfTheirOwn(); }
    }

    private static bool Elsewhere()
        => SMSModForge.Services.Speller.Pending > 0
           || SMSModForge.View.Controls.JigglePreview.PendingLoads > 0;

    /// <summary>What the window waits for on threads of its own now - for saying why a test was slow.</summary>
    internal static string OnThreadsOfTheirOwn()
        => $"speller {SMSModForge.Services.Speller.Pending}, bust pictures {SMSModForge.View.Controls.JigglePreview.PendingLoads}";

    /// <summary>All the time <see cref="Pump"/> has waited for that work in this process, how many times it gave up
    /// at ten seconds with it still going, and what was going then: a stall says which it was.</summary>
    internal static long ElsewhereMs, ElsewhereCapped;
    internal static string ElsewhereLast = "";

    /// <summary>
    /// Open or close a dropdown, and return once it has. With Windows'
    /// animations on, a list slides open and shut, and WPF tells the box it
    /// closed - which is what ends a search - only when the slide is over:
    /// measured 2026-10-24, a second after the change rather than within the
    /// <see cref="Pump"/> after it, which four tests had taken for granted.
    /// Opening waits for the popup to be up and its slide (WPF's popups
    /// animate for 150 ms) to be done, so what is drawn is the list at rest.
    /// </summary>
    public static void SetOpen(System.Windows.Controls.ComboBox box, bool open)
    {
        if (box.IsDropDownOpen == open) { Pump(); return; }
        var popup = box.Template?.FindName("PART_Popup", box) as System.Windows.Controls.Primitives.Popup;
        bool done = false;
        EventHandler happened = (_, _) => done = true;
        if (open) { if (popup != null) popup.Opened += happened; }
        else box.DropDownClosed += happened;
        try
        {
            box.IsDropDownOpen = open;
            Pump();
            Until(() => done || popup == null, TimeSpan.FromSeconds(3));
            if (open) Wait(TimeSpan.FromMilliseconds(200));
        }
        finally
        {
            if (popup != null) popup.Opened -= happened;
            box.DropDownClosed -= happened;
        }
    }

    /// <summary>Keep the dispatcher turning until <paramref name="done"/>, or
    /// <paramref name="atMost"/> has passed; whether it came true.</summary>
    public static bool Until(Func<bool> done, TimeSpan atMost)
    {
        var until = DateTime.UtcNow + atMost;
        while (!done() && DateTime.UtcNow < until) Wait(TimeSpan.FromMilliseconds(10));
        return done();
    }

    /// <summary>
    /// Let real time pass with the dispatcher still running.
    /// <para/>
    /// <see cref="Pump"/> drains what is already queued and returns, which
    /// proves nothing about anything on a clock: a DispatcherTimer has not
    /// posted its tick yet, so there is nothing there to drain. Tests of
    /// something that animates need the queue to keep turning while the wall
    /// clock moves, which is what this does.
    /// </summary>
    public static void Wait(TimeSpan howLong)
    {
        var until = DateTime.UtcNow + howLong;
        while (DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(5),
                                           DispatcherPriority.Background,
                                           (_, _) => frame.Continue = false,
                                           Dispatcher.CurrentDispatcher);
            tick.Start();
            Dispatcher.PushFrame(frame);
            tick.Stop();
        }
    }
}
