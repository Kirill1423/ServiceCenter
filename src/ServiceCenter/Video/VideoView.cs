// SPDX-License-Identifier: GPL-3.0-only
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Windows.Media.Playback;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace ServiceCenter;

// One compositor per WPF thread, one media surface per video, one view per window.
internal sealed class VideoView(MediaPlayerSurface surface,Action<Exception> failed):HwndHost
{
    [StructLayout(LayoutKind.Sequential)]
    struct QueueOptions {public int Size,Thread,Apartment;}
    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(QueueOptions options,out IntPtr controller);
    [ThreadStatic] static Windows.System.DispatcherQueueController? controller;
    [ThreadStatic] static Compositor? compositor;
    public static Compositor ForThread()
    {
        if(compositor!=null)return compositor;
        if(Windows.System.DispatcherQueue.GetForCurrentThread()==null)
        {
            var options=new QueueOptions{Size=Marshal.SizeOf<QueueOptions>(),Thread=2,Apartment=2};
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options,out var ptr));
            try{controller=MarshalInspectable<Windows.System.DispatcherQueueController>.FromAbi(ptr);}
            finally{Marshal.Release(ptr);}
        }
        return compositor=new Compositor();
    }
    [ComImport,Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr window,[MarshalAs(UnmanagedType.Bool)]bool topmost,out IntPtr target);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateWindowExW(int ex,string cls,string name,int style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr handle);
    DesktopWindowTarget? target;
    SpriteVisual? sprite;
    CompositionSurfaceBrush? brush;
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var handle=CreateWindowExW(0,"STATIC","",0x50000004,0,0,1,1,parent.Handle,0,0,0);
        if(handle==0)throw new System.ComponentModel.Win32Exception();
        try
        {
            var owner=surface.Compositor;
            owner.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(handle,true,out var raw);
            try{target=MarshalInspectable<DesktopWindowTarget>.FromAbi(raw);}
            finally{Marshal.Release(raw);}
            brush=owner.CreateSurfaceBrush(surface.CompositionSurface);
            brush.Stretch=CompositionStretch.Uniform;
            brush.HorizontalAlignmentRatio=brush.VerticalAlignmentRatio=.5f;
            sprite=owner.CreateSpriteVisual();
            sprite.RelativeSizeAdjustment=Vector2.One;
            sprite.Brush=brush;
            target.Root=sprite;
        }
        catch(Exception error){Dispatcher.BeginInvoke(()=>failed(error));}
        return new HandleRef(this,handle);
    }
    protected override void DestroyWindowCore(HandleRef handle)
    {
        target?.Dispose();target=null;
        sprite?.Dispose();sprite=null;
        brush?.Dispose();brush=null;
        DestroyWindow(handle.Handle);
    }
}
