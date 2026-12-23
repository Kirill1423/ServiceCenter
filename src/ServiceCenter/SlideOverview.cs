// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    void OpenSlideOverview()
    {
        if(presenterDocument is not {Slides.Count:>0} document||testPreviewActive)return;
        var dialog=CreateSlideOverview(document);
        dialog.ShowDialog();
    }

    Window CreateSlideOverview(PresenterDocument document)
    {
        var body=new DockPanel{Margin=new Thickness(16)};
        var title=T("Все слайды","Усі слайди");
        var dialog=AppDialogs.Create(this,title,body,(int)Math.Clamp(ActualWidth-64,430,1500),
            (int)Math.Clamp(ActualHeight-72,300,960));
        dialog.Tag="SlideOverview";
        var toolbar=new WrapPanel{Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(toolbar,Dock.Top);body.Children.Add(toolbar);
        var counter=Text("");counter.FontSize=18;counter.FontWeight=FontWeights.SemiBold;
        toolbar.Children.Add(counter);
        var zoom=new Slider{Minimum=220,Maximum=680,Value=Math.Clamp(state.OverviewWidth,220,680),
            Width=170,TickFrequency=20,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center,
            Tag="OverviewZoom",Margin=new Thickness(10,0,10,0)};
        System.Windows.Automation.AutomationProperties.SetName(zoom,T("Размер миниатюр","Розмір мініатюр"));
        toolbar.Children.Add(Button("−",()=>zoom.Value-=40));toolbar.Children.Add(zoom);
        toolbar.Children.Add(Button("+",()=>zoom.Value+=40));
        var footer=new WrapPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);body.Children.Add(footer);
        var grid=new UniformGrid{Columns=3,VerticalAlignment=VerticalAlignment.Top};
        var scroll=new ScrollViewer{Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        body.Children.Add(scroll);
        int selected=previewSlide;
        var cards=new List<Button>();
        var labels=new List<TextBlock>();
        var images=new List<Image>();
        bool Valid()=>ReferenceEquals(presenterDocument,document)&&!closingWindow&&!testPreviewActive;
        void Select(int index)
        {
            if(!Valid()){dialog.Close();return;}
            cards[selected].ClearValue(Control.BorderBrushProperty);
            labels[selected].Foreground=fg;labels[selected].FontWeight=FontWeights.Normal;
            selected=previewSlide=index;
            cards[index].BorderBrush=accent;
            labels[index].Foreground=accent;labels[index].FontWeight=FontWeights.Bold;
            counter.Text="Слайд "+(index+1)+" / "+cards.Count;
            UpdatePresenterSlide();
        }
        var send=Button(T("На экран","На екран"),()=>{
            if(Valid()){Select(selected);SendToOutput();}
            dialog.Close();
        });
        send.Style=(Style)FindResource("AccentButton");
        footer.Children.Add(send);
        footer.Children.Add(Button(T("Вернуться","Повернутися"),dialog.Close));
        footer.Children.Add(Text(T("Выбор слайда меняет только предпросмотр.","Вибір слайда змінює лише передперегляд."),true));
        for(int i=0;i<document.Slides.Count;i++)
        {
            int index=i;
            var stack=new DockPanel();
            var number=Text($"{i+1}"+(document.Notes?.HasNote(i)==true?T("   ·   Заметка","   ·   Нотатка"):""));
            labels.Add(number);DockPanel.SetDock(number,Dock.Bottom);stack.Children.Add(number);
            var image=new Image{Stretch=Stretch.Uniform};
            stack.Children.Add(image);images.Add(image);
            var card=Button("",()=>Select(index));
            card.Content=stack;card.Tag="SlideCard:"+index;
            card.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            card.VerticalContentAlignment=VerticalAlignment.Stretch;
            card.Padding=new Thickness(6);card.Margin=new Thickness(5);
            System.Windows.Automation.AutomationProperties.SetName(card,"Слайд "+(index+1));
            cards.Add(card);grid.Children.Add(card);
        }
        cards[selected].BorderBrush=accent;
        labels[selected].Foreground=accent;labels[selected].FontWeight=FontWeights.Bold;
        counter.Text="Слайд "+(selected+1)+" / "+cards.Count;
        int revision=0;
        bool loading=false;
        // Only retain images for the viewport and one adjacent row. Coalesce resize and scroll events.
        async void Refresh()
        {
            revision++;
            if(loading||!dialog.IsVisible||scroll.ViewportWidth<1)return;
            loading=true;
            try
            {
                int pass;
                do
                {
                    pass=revision;
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if(!dialog.IsVisible||!Valid())return;
                    var columns=grid.Columns;
                    var height=grid.ActualHeight/Math.Ceiling((double)cards.Count/columns);
                    if(height<=0)return;
                    int start=Math.Max(0,((int)(scroll.VerticalOffset/height)-1)*columns);
                    int end=Math.Min(cards.Count,((int)((scroll.VerticalOffset+scroll.ViewportHeight)/height)+2)*columns);
                    int width=Math.Clamp((int)(scroll.ViewportWidth/columns*VisualTreeHelper.GetDpi(dialog).DpiScaleX),200,1440);
                    for(int i=0;i<images.Count;i++)if(i<start||i>=end)images[i].Source=null;
                    for(int i=start;i<end&&pass==revision&&dialog.IsVisible&&Valid();i++)
                    {
                        if(images[i].Source is BitmapSource loaded&&loaded.PixelWidth>=width)continue;
                        var page=document.Slides[i];
                        try
                        {
                            BitmapSource source;
                            if(page is CachedSlide cached)
                            {
                                int pixels=Math.Min(width,Math.Max(1,(int)(8192*page.Width/page.Height)));
                                source=await Task.Run(()=>CachedSlide.Read(cached.Png(),pixels));
                            }
                            else source=SlideBitmap.Source(page,width);
                            if(dialog.IsVisible&&Valid()&&pass==revision)images[i].Source=source;
                        }
                        catch(Exception ex){cards[i].ToolTip=ex.Message;}
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    }
                }while(pass!=revision&&dialog.IsVisible);
            }
            finally{loading=false;}
        }
        void ArrangeCards()
        {
            if(scroll.ViewportWidth<=0)return;
            int count=Math.Max(1,(int)(scroll.ViewportWidth/zoom.Value));
            grid.Columns=count;
            var h=Math.Max(110,(scroll.ViewportWidth/count-22)*9/16+58);
            foreach(var card in cards)card.Height=h;
            grid.UpdateLayout();
            cards[selected].BringIntoView();Refresh();
        }
        dialog.ContentRendered+=(_,_)=>{ArrangeCards();cards[selected].Focus();};
        scroll.SizeChanged+=(_,_)=>ArrangeCards();
        scroll.ScrollChanged+=(_,_)=>Refresh();
        zoom.ValueChanged+=(_,_)=>ArrangeCards();
        dialog.Closed+=(_,_)=>{
            revision++;
            foreach(var image in images)image.Source=null;
            state.OverviewWidth=(int)zoom.Value;Schedule();
        };
        dialog.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;dialog.Close();return;}
            if(zoom.IsKeyboardFocusWithin)return;
            var offset=e.Key switch{Key.Left=>-1,Key.Right=>1,Key.Up=>-grid.Columns,Key.Down=>grid.Columns,_=>0};
            if(offset==0)return;
            e.Handled=true;Select(Math.Clamp(selected+offset,0,cards.Count-1));cards[selected].Focus();
        };
        return dialog;
    }
}
