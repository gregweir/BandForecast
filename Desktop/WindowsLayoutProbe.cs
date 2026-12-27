using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace BandForecast;

// Test only. Send a per-monitor DPI transition to our own isolated window.
// Never change the monitor, registry, or another application's window.
internal static class WindowsLayoutProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint Send(nint hwnd,uint message,nint dpi,ref Rect suggested);

    internal static async Task Apply(Window window)
    {
        var option=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith("--dpi=",StringComparison.Ordinal));
        if(option==null)return;
        if(!OperatingSystem.IsWindows() || !int.TryParse(option[6..],out int percent) || percent is not (100 or 125 or 150 or 175 or 200))
            throw new ArgumentException("Expected a Windows test scale of 100, 125, 150, 175 or 200.");
        await Simulate(window,percent);
    }

    private static async Task Simulate(Window window,int percent)
    {
        var handle=window.TryGetPlatformHandle()!.Handle;
        if(!GetWindowRect(handle,out var rect) || !GetClientRect(handle,out var client))
            throw new InvalidOperationException("No test window bounds");
        // The OS still draws the non-client frame at the actual monitor DPI.
        rect.Right+=(int)Math.Ceiling(window.MinWidth*percent/100d)-client.Right;
        rect.Bottom+=(int)Math.Ceiling(window.MinHeight*percent/100d)-client.Bottom;
        int dpi=96*percent/100;
        Send(handle,0x02E0,dpi|(dpi<<16),ref rect);
        await Task.Delay(200);
        if(Math.Abs(window.RenderScaling-percent/100d)>.001)
            throw new InvalidOperationException($"DPI change ignored. Window scale {window.RenderScaling}");
        Console.WriteLine($"PASS Windows test window scale {window.RenderScaling:P0}");
    }

    internal static async Task MoveCheck(Window window,Func<string,Task> verify)
    {
        var origin=window.Screens.ScreenFromWindow(window)??throw new InvalidOperationException("Missing screen");
        var target=window.Screens.All.FirstOrDefault(s=>Math.Abs(s.Scaling-origin.Scaling)>.001);
        var start=window.Position;
        var initial=window.RenderScaling;
        if(target!=null)
        {
            async Task Move(Screen screen,Avalonia.PixelPoint point,string name)
            {
                window.Position=point;
                for(int i=0;i<40;i++)
                {
                    await Task.Delay(75);
                    if(window.Screens.ScreenFromWindow(window)?.Bounds==screen.Bounds &&
                        Math.Abs(window.RenderScaling-screen.Scaling)<.001)
                    {
                        await verify(name);
                        Console.WriteLine($"PASS physical move {name} {screen.Scaling:P0}");
                        return;
                    }
                }
                throw new InvalidOperationException("Failed to reach the expected monitor and DPI.");
            }
            await Move(target,new(target.WorkingArea.X+32,target.WorkingArea.Y+48),"other-monitor");
            await Move(origin,start,"original-monitor");
            return;
        }
        Console.WriteLine("SKIP physical move. No second screen with different scaling. Simulating DPI changes only.");
        foreach(int percent in new[]{150,125,200,175,100})
        {
            await Simulate(window,percent);
            await verify($"simulated-{percent}");
        }
        if(Math.Abs(initial-window.RenderScaling)>.001)
            await Simulate(window,(int)Math.Round(initial*100));
    }
}
