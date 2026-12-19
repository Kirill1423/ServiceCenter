// ServiceCenter integration, 2026-12-01. SPDX-License-Identifier: GPL-3.0-only
#if WINUI3
using System;
using System.Runtime.InteropServices;

namespace Telegram.Services;

internal static partial class ServiceCenterWindow
{
    [LibraryImport("user32.dll")]private static partial uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [LibraryImport("user32.dll")]private static partial IntPtr GetParent(IntPtr window);
    [LibraryImport("user32.dll",SetLastError=true)]private static partial IntPtr SetParent(IntPtr window,IntPtr parent);
    [LibraryImport("user32.dll",EntryPoint="GetWindowLongW")]private static partial int GetStyle(IntPtr window,int index);
    [LibraryImport("user32.dll",EntryPoint="SetWindowLongW")]private static partial int SetStyle(IntPtr window,int index,int style);
    [LibraryImport("user32.dll")]private static partial int ShowWindow(IntPtr window,int command);
    [LibraryImport("user32.dll")]private static partial int SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);

    [LibraryImport("user32.dll")]private static partial IntPtr GetAncestor(IntPtr window,uint flags);
    [LibraryImport("user32.dll")]private static partial IntPtr GetForegroundWindow();
    [LibraryImport("user32.dll")]private static partial IntPtr GetFocus();
    [LibraryImport("user32.dll")]private static partial IntPtr SetFocus(IntPtr window);
    [LibraryImport("user32.dll")]private static partial int IsChild(IntPtr window,IntPtr child);
    [LibraryImport("user32.dll")]private static partial int IsWindowVisible(IntPtr window);
    [LibraryImport("user32.dll")]private static partial int IsIconic(IntPtr window);

    internal static bool Visible(IntPtr window) =>
        IsWindowVisible(window)!=0 && IsIconic(GetAncestor(window,2))==0;
    internal static bool Focused(IntPtr window)
    {
        if(!Visible(window)||GetForegroundWindow()!=GetAncestor(window,2))return false;
        var focus=GetFocus();
        return focus==window || IsChild(window,focus)!=0;
    }
    internal static void FocusPanel(IntPtr window)
    {
        if(Visible(window)&&GetForegroundWindow()==GetAncestor(window,2)&&!Focused(window))SetFocus(window);
    }

    // Runs on the WinUI UI thread, before the first visible frame. Only accepts the explicitly supplied owner's HWND.
    public static bool Attach(IntPtr window)
    {
        if(!ServiceCenterSelection.Enabled||!long.TryParse(Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_HOST"),out long host)||host==0||!uint.TryParse(Environment.GetEnvironmentVariable("SERVICECENTER_UNIGRAM_PARENT"),out uint owner))return false;
        var parent=new IntPtr(host);GetWindowThreadProcessId(parent,out uint actualOwner);
        if(actualOwner!=owner||actualOwner==Environment.ProcessId)throw new InvalidOperationException("Invalid ServiceCenter container owner.");
        ShowWindow(window,0);
        int style=GetStyle(window,-16),extended=GetStyle(window,-20);
        SetStyle(window,-16,(style&~unchecked((int)0x80cf0000))|0x40000000);
        SetStyle(window,-20,extended&~0x00040301);
        SetParent(window,parent);
        if(GetParent(window)!=parent)throw new InvalidOperationException("Could not attach Unigram to its owner.");
        SetWindowPos(window,IntPtr.Zero,0,0,430,700,0x0074);
        return true;
    }
}
#endif
