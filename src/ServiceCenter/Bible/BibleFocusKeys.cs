using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    HwndSource? bibleKeySource;IntPtr bibleKeyWindow;
    readonly HashSet<int> bibleRegisteredKeys=new();
    bool UniqueBinding(string id)
    {
        try{var all=CurrentBindings();var binding=ParseBinding(all[id]);return all.Where(pair=>pair.Key!=id).All(pair=>ParseBinding(pair.Value)!=binding);}catch{return false;}
    }
    void InitBibleFocusKeys()
    {
        SourceInitialized+=(_,_)=>{bibleKeyWindow=new WindowInteropHelper(this).Handle;bibleKeySource=HwndSource.FromHwnd(bibleKeyWindow);bibleKeySource?.AddHook(BibleFocusMessage);};
        Activated+=(_,_)=>RefreshBibleFocusKeys();
        Deactivated+=(_,_)=>ReleaseBibleFocusKeys();
        Closed+=(_,_)=>{ReleaseBibleFocusKeys();bibleKeySource?.RemoveHook(BibleFocusMessage);bibleKeySource=null;};
    }
    void ReleaseBibleFocusKeys(){foreach(int id in bibleRegisteredKeys)UnregisterHotKey(bibleKeyWindow,id);bibleRegisteredKeys.Clear();}
    void RefreshBibleFocusKeys()
    {
        ReleaseBibleFocusKeys();if(!IsActive||bibleKeyWindow==IntPtr.Zero)return;
        foreach(var binding in new[]{(Id:0x6B31,Name:"reference",Text:state.BibleReferenceKey),(Id:0x6B32,Name:"query",Text:state.BibleQueryKey)})
        {
            try
            {
                if(!UniqueBinding(binding.Name))continue;
                var key=ParseBinding(binding.Text);if(key.Key==Key.F12||key.Modifiers.HasFlag(ModifierKeys.Windows))continue;
                uint modifiers=0x4000;if(key.Modifiers.HasFlag(ModifierKeys.Alt))modifiers|=1;if(key.Modifiers.HasFlag(ModifierKeys.Control))modifiers|=2;if(key.Modifiers.HasFlag(ModifierKeys.Shift))modifiers|=4;
                if(RegisterHotKey(bibleKeyWindow,binding.Id,modifiers,(uint)KeyInterop.VirtualKeyFromKey(key.Key)))bibleRegisteredKeys.Add(binding.Id);
                else
                {
                    int error=Marshal.GetLastWin32Error();
                    status.Text=error==1409?T("Сочетание поиска занято другой программой; измените его в настройках.","Сполучення пошуку зайняте іншою програмою; змініть його в налаштуваннях."):T("Не удалось зарегистрировать клавишу поиска. Код Windows: ","Не вдалося зареєструвати клавішу пошуку. Код Windows: ")+error;
                }
            }catch(ArgumentException){}
        }
    }
    IntPtr BibleFocusMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(message!=0x0312||!bibleRegisteredKeys.Contains(wParam.ToInt32()))return IntPtr.Zero;
        handled=true;var foreground=GetForegroundWindow();
        if(!closingWindow&&IsActive&&(foreground==bibleKeyWindow||GetAncestor(foreground,2)==bibleKeyWindow))FocusBibleSearch(wParam.ToInt32()==0x6B31);
        return IntPtr.Zero;
    }
}
