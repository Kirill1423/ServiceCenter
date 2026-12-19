// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ServiceCenter.Comparison;
using ServiceCenter.Maintenance;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    sealed class ReviewPage
    {
        internal readonly Image Image=new(){Height=240,Stretch=Stretch.Uniform};
        internal readonly TextBlock Page=new(){Margin=new Thickness(10,4,10,4),VerticalAlignment=VerticalAlignment.Center};
        internal readonly TextBlock Words=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)};
        internal readonly TextBlock Location=new(){TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(4,6,4,10)};
        internal readonly ComboBox Choice=new(){Margin=new Thickness(3)};
        internal PresenterDocument? Document;
        internal int Index;
        internal Inspection Current=>(Inspection)Choice.SelectedItem;
        internal void Show(int index)
        {
            var slides=Current.Deck?.Slides;
            int count=slides?.Length??0;
            Index=Math.Clamp(index,0,Math.Max(0,count-1));
            Page.Text=count==0?"—":(Index+1)+" / "+count;
            Location.Text=Current.Path;Location.ToolTip=Current.Path;
            Words.Text=slides==null?Current.Error:slides[Index];
            Image.Source=Document!=null&&Index<Document.Slides.Count?SlideBitmap.Source(Document.Slides[Index],980):null;
        }
        internal void Clear(){Document?.Archive?.Dispose();Document=null;Image.Source=null;}
    }
    void ReviewComparison(Inspection[] files,Inspection selected)
    {
        if(files.Length<2)return;
        var root=new DockPanel{Margin=new Thickness(18)};
        var panel=new StackPanel();
        var title=Text(T("Сравнение версий","Порівняння версій"));title.FontSize=21;title.FontWeight=FontWeights.SemiBold;
        panel.Children.Add(title);
        var summary=Text("",true);summary.Tag="ReviewDiff";panel.Children.Add(summary);
        var changes=new ComboBox{Margin=new Thickness(3,4,3,12),Tag="ReviewChanges"};panel.Children.Add(changes);
        DockPanel.SetDock(panel,Dock.Top);root.Children.Add(panel);
        var sides=new[]{new ReviewPage(),new ReviewPage()};
        var columns=new Grid();columns.ColumnDefinitions.Add(new());columns.ColumnDefinitions.Add(new());
        root.Children.Add(columns);
        var window=AppDialogs.Create(this,title.Text,root,1150,780);window.Tag="ReviewComparison";
        window.MaxHeight=SystemParameters.WorkArea.Height;window.MaxWidth=SystemParameters.WorkArea.Width;
        CancellationTokenSource? pending=null;
        LyricAlignment? alignment=null;
        for(int i=0;i<2;i++)
        {
            var side=sides[i];
            var container=new DockPanel{Margin=new Thickness(6)};
            Grid.SetColumn(container,i);columns.Children.Add(container);
            var group=new StackPanel();DockPanel.SetDock(group,Dock.Top);container.Children.Add(group);
            side.Choice.ItemsSource=files;side.Choice.Tag="Version"+i;
            var primary=files.FirstOrDefault(f=>f.Preferred);
            var first=primary??files.First(f=>f!=selected);
            side.Choice.SelectedItem=i==0?first:selected!=first?selected:files.First(f=>f!=first);
            group.Children.Add(side.Choice);side.Location.Foreground=muted;group.Children.Add(side.Location);
            side.Image.Tag="SlidePreview"+i;
            group.Children.Add(new Border{Child=side.Image,Background=Brushes.Black,CornerRadius=new CornerRadius(5)});
            var navigation=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,2)};
            navigation.Children.Add(Button("←",()=>side.Show(side.Index-1)));side.Page.Foreground=fg;
            navigation.Children.Add(side.Page);navigation.Children.Add(Button("→",()=>side.Show(side.Index+1)));group.Children.Add(navigation);
            side.Words.Foreground=fg;side.Words.FontSize=FontSize+2;
            container.Children.Add(new ScrollViewer{Content=side.Words,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        changes.SelectionChanged+=(_,_)=>{
            int i=changes.SelectedIndex;
            if(i<0||alignment==null)return;
            var diff=alignment.Changes[i];
            if(diff.LocalNumber is int a)sides[0].Show(a-1);
            if(diff.RemoteNumber is int b)sides[1].Show(b-1);
        };
        async Task Load()
        {
            pending?.Cancel();
            using var current=pending=CancellationTokenSource.CreateLinkedTokenSource(preparationLifetime.Token);
            var token=current.Token;
            try
            {
                alignment=null;changes.ItemsSource=null;changes.Visibility=Visibility.Collapsed;
                foreach(var side in sides){side.Clear();side.Show(0);}
                var left=sides[0].Current;var right=sides[1].Current;
                if(left==right){summary.Text=T("Выберите разные файлы","Оберіть різні файли");return;}
                summary.Text=T("Загружаю оригиналы…","Завантажую оригінали…");
                string difference="";
                if(left.Deck!=null&&right.Deck!=null)
                {
                    var map=await Task.Run(()=>new LyricAlignment(left.Deck.Slides,right.Deck.Slides,token),token);
                    token.ThrowIfCancellationRequested();
                    alignment=map;
                    difference=left.Hash==right.Hash?T("Файлы полностью одинаковы","Файли повністю однакові"):
                        map.Changes.Count>0?T("Различий в тексте · ","Відмінностей у тексті · ")+map.Changes.Count:
                        !left.Deck.Slides.Any(t=>t.Length>0)?T("Нет текста для сравнения","Немає тексту для порівняння"):
                        T("Текст совпадает","Текст збігається");
                    if(left.Deck.Layout!=right.Deck.Layout)difference+=T("    ·    Оформление различается","    ·    Оформлення відрізняється");
                    if(map.Changes.Count>0)
                    {
                        string Snippet(LyricAlignment.Word[] w,int from,int to)
                        {
                            if(from==to)return "—";
                            var words=string.Join(' ',w[from..Math.Min(to,from+7)].Select(t=>t.Text));
                            return words+(to-from>7?"…":"");
                        }
                        changes.ItemsSource=map.Changes.Select((d,i)=>{
                            var gap=map.Gaps[i];
                            return $"{i+1}.    {d.LocalNumber?.ToString()??"—"} ↔ {d.RemoteNumber?.ToString()??"—"}     ·     "+
                                Snippet(map.Primary,gap.A,gap.B)+"    /    "+Snippet(map.Local,gap.C,gap.D);
                        }).ToArray();
                        changes.Visibility=Visibility.Visible;changes.SelectedIndex=0;
                    }
                }
                else difference=T("Не все файлы удалось прочитать","Не всі файли вдалося прочитати");
                summary.Text=difference+T("    ·    Подготовка слайдов…","    ·    Підготовка слайдів…");
                foreach(var side in sides)
                {
                    var entry=side.Current;
                    if(entry.Deck==null)continue;
                    if(await PresentationLoader.DigestAsync(entry.Path,token)!=entry.Hash)
                        throw new IOException(T("Файл изменился. Повторите проверку.","Файл змінився. Повторіть перевірку."));
                    var doc=await PresentationLoader.OpenAsync(entry.Path,Path.Combine(store.DirectoryPath,"presentation-cache"),token);
                    if(token.IsCancellationRequested){doc.Archive?.Dispose();return;}
                    side.Document=doc;side.Show(side.Index);
                }
                summary.Text=difference;
            }
            catch(OperationCanceledException)when(token.IsCancellationRequested){}
            catch(Exception ex){if(!token.IsCancellationRequested)summary.Text=ex.Message;}
            finally{if(pending==current)pending=null;}
        }
        foreach(var side in sides)side.Choice.SelectionChanged+=(_,_)=>_=Load();
        window.Closed+=(_,_)=>{pending?.Cancel();foreach(var side in sides)side.Clear();};
        window.Loaded+=(_,_)=>_=Load();
        window.ShowDialog();
    }
}
