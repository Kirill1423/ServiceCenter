// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ServiceCenter.Telegram.Unigram;

// Experimental docking primitive. Only accepts a window of the explicitly
// supplied child process; it never searches for or takes an installed client.
public sealed class NativeDockHost(IntPtr clientWindow,int clientProcessId):HwndHost
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateWindowExW(int ex,string cls,string title,int style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
    [DllImport("user32.dll",SetLastError=true)]static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetParent(IntPtr window,IntPtr parent);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetStyle(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]static extern int SetStyle(IntPtr window,int index,int style);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    IntPtr originalParent;int originalStyle,originalExtendedStyle;bool attached;
    public void AdoptAttachedWindow(IntPtr window,int processId)
    {
        GetWindowThreadProcessId(window,out uint owner);
        if(attached||Handle==IntPtr.Zero||owner!=(uint)processId||processId<=0||GetParent(window)!=Handle)throw new InvalidOperationException("Unigram has not attached its own window to this host.");
        clientWindow=window;clientProcessId=processId;originalParent=IntPtr.Zero;originalStyle=GetStyle(window,-16);originalExtendedStyle=GetStyle(window,-20);attached=true;
        OnWindowPositionChanged(new Rect(0,0,ActualWidth,ActualHeight));
    }
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var container=CreateWindowExW(0,"STATIC","ServiceCenter.Unigram.Dock",0x56000000,0,0,1,1,parent.Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(container==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        if(clientWindow==IntPtr.Zero&&clientProcessId==0)return new(this,container);
        GetWindowThreadProcessId(clientWindow,out uint process);
        if(clientWindow==IntPtr.Zero||process!=(uint)clientProcessId||clientProcessId<=0){DestroyWindow(container);throw new InvalidOperationException("Unigram client window belongs to a different process.");}
        originalParent=GetParent(clientWindow);originalStyle=GetStyle(clientWindow,-16);originalExtendedStyle=GetStyle(clientWindow,-20);
        try
        {
            // Hide before changing the top-level relationship; remove top-level extended chrome too.
            ShowWindow(clientWindow,0);
            if(!IsWindow(clientWindow))throw new InvalidOperationException("Unigram closed while hiding its window.");
            SetStyle(clientWindow,-16,(originalStyle&~unchecked((int)0x80cf0000))|0x40000000);
            if(!IsWindow(clientWindow))throw new InvalidOperationException("Unigram closed while applying child-window style.");
            SetStyle(clientWindow,-20,originalExtendedStyle&~0x00040301);
            Marshal.SetLastPInvokeError(0);var previous=SetParent(clientWindow,container);
            if(previous==IntPtr.Zero&&Marshal.GetLastWin32Error()!=0)throw new Win32Exception(Marshal.GetLastWin32Error());
            if(GetParent(clientWindow)!=container)throw new InvalidOperationException("Unigram did not attach to its container.");
            attached=true;SetWindowPos(clientWindow,IntPtr.Zero,0,0,1,1,0x0074);return new(this,container);
        }
        catch{SetParent(clientWindow,originalParent);SetStyle(clientWindow,-16,originalStyle);SetStyle(clientWindow,-20,originalExtendedStyle);DestroyWindow(container);throw;}
    }
    protected override void OnWindowPositionChanged(Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        if(attached)SetWindowPos(clientWindow,IntPtr.Zero,0,0,Math.Max(1,(int)bounds.Width),Math.Max(1,(int)bounds.Height),0x0034);
    }
    protected override void DestroyWindowCore(HandleRef window)
    {
        if(attached){ShowWindow(clientWindow,0);SetParent(clientWindow,originalParent);SetStyle(clientWindow,-16,originalStyle);SetStyle(clientWindow,-20,originalExtendedStyle);attached=false;}
        DestroyWindow(window.Handle);
    }
}
