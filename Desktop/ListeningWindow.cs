using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Threading;

namespace BandForecast;

internal class ListeningWindow : Window
{
    // On Linux give the AT-SPI bridge a turn to attach newly laid out controls.
    // Never take focus back from a user who has already moved on.
    protected static DispatcherPriority ReadingPriority =>
        OperatingSystem.IsLinux() ? DispatcherPriority.Background : DispatcherPriority.Loaded;

    internal void ReadOnOpen(Control target)
    {
        if (!OperatingSystem.IsLinux())
        {
            Opened += (_, _) => target.Focus(NavigationMethod.Tab);
            return;
        }
        // Some X11 window managers leave the disabled owner active until
        // the next keystroke. Only activate the dialog from its own owner.
        Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible) return;
            if (!IsActive && Owner is Window { IsActive: true }) Activate();
            if (IsActive) ScheduleIntro();
            else Activated += StartReading;
        }, ReadingPriority);
        void StartReading(object? sender, EventArgs args)
        {
            Activated -= StartReading;
            ScheduleIntro();
        }
        void ScheduleIntro()
        {
            // Orca samples the newly active window during the opening Enter.
            // Let that key finish before presenting the first reading stop.
            DispatcherTimer.RunOnce(() =>
            {
                if (IsActive && FocusManager?.GetFocusedElement() is null or Window &&
                    TopLevel.GetTopLevel(target) == this)
                    target.Focus(NavigationMethod.Tab);
            }, TimeSpan.FromMilliseconds(180), ReadingPriority);
        }
    }

    internal void FocusReading(Control target, NavigationMethod method = NavigationMethod.Tab)
    {
        if (!OperatingSystem.IsLinux()) { target.Focus(method); return; }
        Dispatcher.UIThread.Post(() =>
        {
            var focused = FocusManager?.GetFocusedElement();
            if (IsActive && focused is null or Window or Control { IsEffectivelyVisible: false } &&
                target.IsEffectivelyVisible && TopLevel.GetTopLevel(target) == this)
                target.Focus(method);
        }, ReadingPriority);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        OperatingSystem.IsLinux() ? new LinuxWindowPeer(this) : base.OnCreateAutomationPeer();

    // AT-SPI resolves focus against attached children. Keep reading targets at
    // the window level so a reader needn't explore every new layout first.
    private sealed class LinuxWindowPeer : WindowAutomationPeer
    {
        private readonly List<Control> current = new();
        private readonly List<Control> scratch = new();
        private bool tracking;

        public LinuxWindowPeer(Window window) : base(window)
        {
            window.LayoutUpdated += (_, _) =>
            {
                if (!tracking) return;
                scratch.Clear();
                Collect(window, scratch);
                if (!scratch.SequenceEqual(current))
                {
                    tracking = false;
                    current.Clear();
                    InvalidateChildren();
                }
                scratch.Clear();
            };
        }

        private static void Collect(Control parent, List<Control> result)
        {
            foreach (var visual in parent.GetVisualChildren())
            {
                if (visual is not Control child || !child.IsVisible) continue;
                if (child is Panel or Border or ContentPresenter or ScrollViewer or Decorator or
                    Avalonia.Controls.Primitives.VisualLayerManager &&
                    !child.Focusable && string.IsNullOrEmpty(AutomationProperties.GetName(child)))
                    Collect(child, result);
                else result.Add(child);
            }
        }

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore()
        {
            current.Clear();
            Collect(Owner, current);
            tracking = true;
            var peers = new List<AutomationPeer>();
            // Preserve the window decoration and overlay peer supplied by Avalonia.
            if (base.GetChildrenCore() is { } roots)
                peers.AddRange(roots.Where(peer => peer is not ControlAutomationPeer));
            peers.AddRange(current.Select(GetOrCreate));
            return peers;
        }
    }
}
