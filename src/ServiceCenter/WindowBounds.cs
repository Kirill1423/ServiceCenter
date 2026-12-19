// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ServiceCenter;

// Only the operator window uses the work area. The projector still uses the whole display.
public sealed partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PixelPoint { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct PixelRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public PixelRect Monitor,Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct MinMaxInfo { public PixelPoint Reserved,Size,Position,MinTrack,MaxTrack; }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out PixelRect rect);
    [DllImport("user32.dll",EntryPoint="SetWindowPos")] static extern bool PositionOperator(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);

    static bool ReadWorkArea(IntPtr hwnd,out MonitorInfo info)
    {
        info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        return GetMonitorInfo(MonitorFromWindow(hwnd,2),ref info) &&
               info.Work.Right>info.Work.Left && info.Work.Bottom>info.Work.Top;
    }

    IntPtr OperatorBoundsMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        const int GetMinMaxInfo=0x0024;
        if(message==GetMinMaxInfo && lParam!=IntPtr.Zero && ReadWorkArea(hwnd,out var info))
        {
            var limits=Marshal.PtrToStructure<MinMaxInfo>(lParam);
            // Windows expects the maximized origin relative to this monitor, in device pixels.
            limits.Position.X=info.Work.Left-info.Monitor.Left;
            limits.Position.Y=info.Work.Top-info.Monitor.Top;
            limits.Size.X=info.Work.Right-info.Work.Left;
            limits.Size.Y=info.Work.Bottom-info.Work.Top;
            var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(this);
            limits.MinTrack.X=Math.Max(limits.MinTrack.X,(int)Math.Ceiling(MinWidth*dpi.DpiScaleX));
            limits.MinTrack.Y=Math.Max(limits.MinTrack.Y,(int)Math.Ceiling(MinHeight*dpi.DpiScaleY));
            Marshal.StructureToPtr(limits,lParam,false);
            handled=true;
        }
        return IntPtr.Zero;
    }

    void InitOperatorBounds()
    {
        // The custom title replaces the non-client frame. Keeping the standard caption
        // causes Windows to add an invisible resize margin outside the work area.
        WindowStyle=WindowStyle.None;
        HwndSource? source=null;
        void CheckMaximizedBounds()
        {
            if(source==null || source.IsDisposed || WindowState!=WindowState.Maximized)return;
            var hwnd=source.Handle;
            if(!IsZoomed(hwnd)||!ReadWorkArea(hwnd,out var info)||!GetWindowRect(hwnd,out var actual))return;
            var work=info.Work;
            if(actual.Left==work.Left && actual.Top==work.Top && actual.Right==work.Right && actual.Bottom==work.Bottom)return;
            const uint NoZOrder=0x4,NoActivate=0x10,NoOwnerZOrder=0x200;
            PositionOperator(hwnd,IntPtr.Zero,work.Left,work.Top,work.Right-work.Left,work.Bottom-work.Top,NoZOrder|NoActivate|NoOwnerZOrder);
        }
        SourceInitialized+=(_,_)=>{
            source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(OperatorBoundsMessage);
        };
        // A restored maximized session can receive its first size before SourceInitialized.
        Loaded+=(_,_)=>CheckMaximizedBounds();
        StateChanged+=(_,_)=>{
            if(WindowState==WindowState.Maximized)Dispatcher.InvokeAsync(CheckMaximizedBounds,DispatcherPriority.Loaded);
        };
        Closed+=(_,_)=>{
            if(source is {IsDisposed:false})source.RemoveHook(OperatorBoundsMessage);
            source=null;
        };
    }
}
