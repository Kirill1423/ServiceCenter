using System.IO;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static int MotionTime(int ms)=>Math.Clamp(ms,60,500);

    Action MotionSettings(StackPanel form)
    {
        form.Children.Add(new TextBlock{Text=T("Анимации","Анімації"),Style=(Style)FindResource("SectionHeading")});
        Action Row(string key,string label,bool enabled,int ms,Action<bool,int> set)
        {
            var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
            var check=new CheckBox{Content=label,Tag=key+"Motion",IsChecked=enabled,VerticalAlignment=VerticalAlignment.Center};
            var duration=new Slider{Minimum=60,Maximum=500,TickFrequency=10,IsSnapToTickEnabled=true,
                Value=MotionTime(ms),Width=126,Tag=key+"MotionMs",VerticalAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(duration,label+" (мс)");
            var value=new TextBlock{Width=64,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            void Refresh(){duration.IsEnabled=check.IsChecked==true;value.Text=$"{duration.Value:0} мс";}
            duration.ValueChanged+=(_,_)=>Refresh();check.Click+=(_,_)=>Refresh();Refresh();
            DockPanel.SetDock(value,Dock.Right);DockPanel.SetDock(duration,Dock.Right);
            row.Children.Add(value);row.Children.Add(duration);row.Children.Add(check);form.Children.Add(row);
            return ()=>set(check.IsChecked==true,(int)duration.Value);
        }
        var ui=Row("Interface",T("Интерфейс","Інтерфейс"),state.InterfaceMotion,state.InterfaceMotionMs,(on,ms)=>(state.InterfaceMotion,state.InterfaceMotionMs)=(on,ms));
        var bible=Row("Bible",T("Библия на экране","Біблія на екрані"),state.BibleMotion,state.BibleMotionMs,(on,ms)=>(state.BibleMotion,state.BibleMotionMs)=(on,ms));
        var slides=Row("Slides",T("Презентации на экране","Презентації на екрані"),state.SlidesMotion,state.SlidesMotionMs,(on,ms)=>(state.SlidesMotion,state.SlidesMotionMs)=(on,ms));
        var telegram=Row("Telegram","Telegram",state.TelegramMotion,state.TelegramMotionMs,(on,ms)=>(state.TelegramMotion,state.TelegramMotionMs)=(on,ms));
        return ()=>{ui();bible();slides();telegram();ApplyMotion();};
    }

    void ApplyMotion()
    {
        UiMotion.InterfaceOn=state.InterfaceMotion;
        UiMotion.Duration=MotionTime(state.InterfaceMotionMs);
        searchPopup.PopupAnimation=UiMotion.Enabled?PopupAnimation.Fade:PopupAnimation.None;
        var profile=Path.Combine(store.DirectoryPath,"Unigram");
        if(Directory.Exists(profile))WriteTelegramMotion(profile);
    }

    void WriteTelegramMotion(string profile)
    {
        try
        {
            Directory.CreateDirectory(profile);
            var file=Path.Combine(profile,"motion.ms");
            var value=state.TelegramMotion&&UiMotion.Allowed?MotionTime(state.TelegramMotionMs).ToString():"0";
            if(!File.Exists(file)||File.ReadAllText(file)!=value)File.WriteAllText(file,value);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){System.Diagnostics.Trace.WriteLine(ex.Message);}
    }

    static void EnterView(UIElement target,double x,double y)
    {
        if(!UiMotion.Enabled)return;
        UiMotion.FadeIn(target);
        if(target.RenderTransform!=Transform.Identity&&target.RenderTransform is not TranslateTransform)return;
        var shift=new TranslateTransform();
        target.RenderTransform=shift;
        DoubleAnimation Move(double from)=>new(from,0,TimeSpan.FromMilliseconds(UiMotion.Duration))
            {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
        if(x!=0)shift.BeginAnimation(TranslateTransform.XProperty,Move(x));
        if(y!=0)shift.BeginAnimation(TranslateTransform.YProperty,Move(y));
    }

    static void PopupOpened(object? sender,EventArgs args)
    {
        if(sender is Popup {Child:UIElement child})EnterView(child,0,-8);
    }
    static bool handlersInstalled;
    void InstallMotion()
    {
        AddHandler(Selector.SelectionChangedEvent,new SelectionChangedEventHandler((_,args)=>
        {
            if(!UiMotion.Enabled||args.OriginalSource is not ListBox list||list==queueList||args.AddedItems.Count!=1||
                list.ItemContainerGenerator.ContainerFromItem(args.AddedItems[0]!) is not ListBoxItem item)return;
            double dy=0;
            if(args.RemovedItems.Count==1&&list.ItemContainerGenerator.ContainerFromItem(args.RemovedItems[0]!) is ListBoxItem old)
                dy=Math.Clamp(old.TranslatePoint(new Point(),list).Y-item.TranslatePoint(new Point(),list).Y,-24,24);
            EnterView(item,0,dy);
        }),true);
        if(handlersInstalled)return;
        handlersInstalled=true;
        EventManager.RegisterClassHandler(typeof(Popup),FrameworkElement.LoadedEvent,new RoutedEventHandler((s,_)=>{
            if(s is not Popup popup)return;
            popup.SetCurrentValue(Popup.PopupAnimationProperty,UiMotion.Enabled&&popup.AllowsTransparency?PopupAnimation.Fade:PopupAnimation.None);
            popup.Opened-=PopupOpened;popup.Opened+=PopupOpened;
            if(popup.IsOpen)PopupOpened(popup,EventArgs.Empty);
        }));
        EventManager.RegisterClassHandler(typeof(ContextMenu),ContextMenu.OpenedEvent,new RoutedEventHandler((s,_)=>EnterView((ContextMenu)s,0,-8)));
        EventManager.RegisterClassHandler(typeof(Window),LoadedEvent,new RoutedEventHandler((s,_)=>{
            if(s is Window {Owner:MainWindow,Content:UIElement body} and not OutputWindow)EnterView(body,0,12);
        }));
    }

    // Draw the outgoing view above the new layout. The overlay cannot take focus or intercept clicks.
    sealed class OutgoingView(UIElement host,ImageSource picture,Rect bounds):Adorner(host)
    {
        protected override void OnRender(DrawingContext dc)=>dc.DrawImage(picture,bounds);
    }

    readonly Dictionary<string,OutgoingView> outgoingViews=new();
    void LeaveView(string key,FrameworkElement? source)
    {
        var layer=AdornerLayer.GetAdornerLayer(panels);
        if(layer==null)return;
        if(outgoingViews.Remove(key,out var old))layer.Remove(old);
        if(!UiMotion.Enabled||source?.IsVisible!=true||source.ActualWidth<1||source.ActualHeight<1||
            !panels.IsAncestorOf(source))return;
        var bounds=new Rect(source.TranslatePoint(new Point(),panels),source.RenderSize);
        var scale=Math.Min(1,1280/Math.Max(bounds.Width,bounds.Height));
        var image=new RenderTargetBitmap(Math.Max(1,(int)(bounds.Width*scale)),Math.Max(1,(int)(bounds.Height*scale)),
            96*scale,96*scale,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())dc.DrawRectangle(new VisualBrush(source),null,new Rect(source.RenderSize));
        image.Render(drawing);
        image.Freeze();
        var shift=new TranslateTransform();
        var ghost=new OutgoingView(panels,image,bounds){IsHitTestVisible=false,Focusable=false,RenderTransform=shift};
        outgoingViews[key]=ghost;
        layer.Add(ghost);
        var duration=TimeSpan.FromMilliseconds(UiMotion.Duration);
        var fade=new DoubleAnimation(1,0,duration);
        fade.Completed+=(_,_)=>{
            if(outgoingViews.TryGetValue(key,out var current)&&current==ghost){layer.Remove(ghost);outgoingViews.Remove(key);}
        };
        ghost.BeginAnimation(OpacityProperty,fade);
        shift.BeginAnimation(key=="materials"?TranslateTransform.YProperty:TranslateTransform.XProperty,
            new DoubleAnimation(0,key=="bible"?-28:28,duration));
    }

    void AnimatePanel(string key)
    {
        var opening=PanelVisible(key);
        EnterView(opening?PanelFrame(key):panelRails[key],key=="materials"?0:(key=="bible"?-1:1)*(opening?28:10),key=="materials"?18:0);
    }

    string[] QueuePositions()=>queueList.Items.OfType<Song>().Select(s=>s.Path).ToArray();
    int queueMotionVersion;
    void AnimateQueue(string[] before)
    {
        int request=++queueMotionVersion;
        if(!UiMotion.Enabled||!queueList.IsVisible)return;
        var after=QueuePositions();
        if(before.SequenceEqual(after))return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
        {
            if(request!=queueMotionVersion||!queueList.IsVisible)return;
            var positions=new Dictionary<string,Queue<int>>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<before.Length;i++)
            {
                if(!positions.TryGetValue(before[i],out var indices))positions[before[i]]=indices=new();
                indices.Enqueue(i);
            }
            for(int i=0;i<after.Length;i++)
            {
                int old=positions.TryGetValue(after[i],out var indices)&&indices.TryDequeue(out var index)?index:-1;
                if(old!=i&&queueList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem row)
                    EnterView(row,old<0?14:0,old<0?0:Math.Clamp((old-i)*row.ActualHeight,-48,48));
            }
        }));
    }
}
