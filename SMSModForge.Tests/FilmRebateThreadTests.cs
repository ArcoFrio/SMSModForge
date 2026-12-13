using System;
using System.Threading;
using SMSModForge.Services;
using SMSModForge.View.Controls;
using Xunit;

namespace SMSModForge.Tests;

/// <summary>
/// The preview quality and backdrop are one setting each for every preview, and each film rebate listens for them.
/// A rebate belongs to the thread that made it; a preset moved on another thread (a test's own, while a window an
/// earlier test made still stood on the harness's) threw from the rebate's listener, and failed whichever test moved
/// it (2.0.0's suite, three tests that passed alone).
/// </summary>
[Trait("Speed", "Slow")]   // moves the editor-wide preview backdrop
public sealed class FilmRebateThreadTests
{
    [Fact]
    public void A_preset_moved_on_another_thread_leaves_a_rebate_alone()
    {
        using var made = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var owner = new Thread(() =>
        {
            TestDesktop.Enter();
            var rebate = new FilmRebate();   // held: it listens weakly, and a rebate collected hears nothing
            // Laid out, as one on screen is: one never laid out has nothing to draw again, and asks for nothing.
            rebate.Measure(new System.Windows.Size(200, 100));
            rebate.Arrange(new System.Windows.Rect(0, 0, 200, 100));
            made.Set();
            done.Wait();   // kept alive, as a window's thread is, with nothing running its queue
            GC.KeepAlive(rebate);
        });
        owner.SetApartmentState(ApartmentState.STA);
        owner.IsBackground = true;
        owner.Start();
        made.Wait();

        var was = PreviewBackdropManager.Current;
        try
        {
            foreach (var backdrop in PreviewBackdropManager.All) PreviewBackdropManager.Apply(backdrop);
        }
        finally
        {
            PreviewBackdropManager.Apply(was);
            done.Set();
            owner.Join();
        }
    }
}
