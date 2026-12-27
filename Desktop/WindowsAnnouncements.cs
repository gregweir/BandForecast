using Avalonia.Controls;
using System.Runtime.InteropServices;

namespace BandForecast;

// One advisory UI Automation event. The reader controls speech and braille.
internal static class WindowsAnnouncements
{
    private const int Other=4, CurrentThenMostRecent=4;

    public static bool BackgroundAlert(Window popup,string message)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10) ||
           popup.TryGetPlatformHandle() is not {Handle:var hwnd} || hwnd==0 || !UiaClientsAreListening())return false;
        const int SystemAlert=20023;
        try{return UiaRaiseAutomationEvent(new NoticeSource(hwnd,message),SystemAlert)>=0;}
        catch(COMException){return false;}
    }

    public static void Send(Window source,string message,string activity="BandForecast.Listening",bool all=false)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,16299) ||
           source.TryGetPlatformHandle() is not {Handle:var hwnd} || hwnd==0)return;
        if(!UiaClientsAreListening())return;
        try
        {
            const int All=2;
            _=UiaRaiseNotificationEvent(new NoticeSource(hwnd),Other,all?All:CurrentThenMostRecent,message,activity);
        }
        catch(COMException) { } // A disconnected reader must not affect the visual notice.
    }

    [ComVisible(true),Guid("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRawElementProviderSimple
    {
        int ProviderOptions {get;}
        nint GetPatternProvider(int patternId);
        [return:MarshalAs(UnmanagedType.Struct)] object? GetPropertyValue(int propertyId);
        nint HostRawElementProvider {get;}
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    private sealed class NoticeSource(nint hwnd,string name="BandForecast"):IRawElementProviderSimple
    {
        public int ProviderOptions=>2; // ServerSideProvider
        public nint GetPatternProvider(int patternId)=>0;
        public object? GetPropertyValue(int propertyId)=>propertyId==30005?name:null;
        public nint HostRawElementProvider=>UiaHostProviderFromHwnd(hwnd,out var host)>=0?host:0;
    }

    [DllImport("UIAutomationCore.dll")]
    private static extern int UiaRaiseAutomationEvent([MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple provider,int id);
    [DllImport("UIAutomationCore.dll")]
    private static extern bool UiaClientsAreListening();
    [DllImport("UIAutomationCore.dll")]
    private static extern int UiaHostProviderFromHwnd(nint hwnd,out nint provider);
    [DllImport("UIAutomationCore.dll")]
    private static extern int UiaRaiseNotificationEvent([MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple provider,int kind,int processing,
        [MarshalAs(UnmanagedType.BStr)]string message,[MarshalAs(UnmanagedType.BStr)]string activity);
}
