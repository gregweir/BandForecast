using Avalonia.Controls;
using System.Runtime.InteropServices;

namespace BandForecast;

// A timer wake can run the UI thread long before the display or the user returns.
internal sealed class WindowsNoticeSession : IDisposable
{
    private static readonly Guid DisplayStatus=new("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5");
    private readonly Window owner;
    private readonly nint registration;
    private bool lit;

    public WindowsNoticeSession(Window window)
    {
        owner=window;
        Win32Properties.AddWndProcHookCallback(owner,PowerMessage);
        var setting=DisplayStatus;
        registration=RegisterPowerSettingNotification(window.TryGetPlatformHandle()!.Handle,ref setting,0);
        // Without display events we can still check the session lock.
        if(registration==0)lit=true;
    }

    private nint PowerMessage(nint hwnd,uint message,nint wParam,nint data,ref bool handled)
    {
        // WM_POWERBROADCAST / PBT_POWERSETTINGCHANGE, POWERBROADCAST_SETTING
        if(message==0x218 && wParam==0x8013 && data!=0 &&
           Marshal.PtrToStructure<Guid>(data)==DisplayStatus && Marshal.ReadInt32(data,16)==4)
            lit=Marshal.ReadInt32(data,20)!=0;
        return 0;
    }

    public bool Ready()
    {
        const int CurrentSession=-1, SessionInfoEx=25;
        if(!lit || !WTSQuerySessionInformationW(0,CurrentSession,SessionInfoEx,out var buffer,out var length))
            return false;
        try
        {
            // WTSINFOEXW level 1 union is 8-byte aligned. Read only state and lock flags.
            const int Active=0, Unlocked=1;
            return length>=20 && Marshal.ReadInt32(buffer)==1 &&
                Marshal.ReadInt32(buffer,12)==Active && Marshal.ReadInt32(buffer,16)==Unlocked;
        }
        finally { WTSFreeMemory(buffer); }
    }

    public void Dispose()
    {
        if(registration!=0)UnregisterPowerSettingNotification(registration);
        Win32Properties.RemoveWndProcHookCallback(owner,PowerMessage);
    }

    [DllImport("user32.dll")] private static extern nint RegisterPowerSettingNotification(nint hwnd,ref Guid setting,int flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(nint handle);
    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server,int session,int info,out nint buffer,out int length);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint buffer);
}
