// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly List<string> choirPaths=[];
    readonly Dictionary<string,(DateTime Changed,int Slide)> choirStarts=new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim choirLoader=new(1,1);

    static int ChoirStart(string[] lines,string path)
    {
        int first=Array.FindIndex(lines,line=>line.Any(char.IsLetter));
        if(first<0)return 0;
        string label=lines[first].Trim();
        string name=Path.GetFileNameWithoutExtension(path).Replace('_',' ');
        if(!label.Contains('\n')&&(label.Equals(name,StringComparison.OrdinalIgnoreCase)||
            new[]{"Хор","Вступление","Вступ","Интро","Intro","Instrumental","Музика","Музыка"}.Contains(label,StringComparer.OrdinalIgnoreCase)))
        {
            int next=Array.FindIndex(lines,first+1,line=>line.Any(char.IsLetter));
            if(next>=0)return next;
        }
        return first;
    }

    void OpenChoir()
    {
        if(closingWindow||testPreviewActive)return;
        var selected=queueList.SelectedItems.OfType<Song>().Select(s=>s.Path).ToArray();
        if(choirPaths.Count==0)
        {
            choirPaths.Clear();
            var paths=selected.Length>1?selected:state.SongQueue.Count<=6?state.SongQueue.ToArray():selected;
            choirPaths.AddRange(paths.Where(LibraryService.Supported).Distinct(StringComparer.OrdinalIgnoreCase));
        }
        else if(selected.Length>1)
        {
            foreach(var path in selected.Where(LibraryService.Supported))
                if(!choirPaths.Contains(path,StringComparer.OrdinalIgnoreCase))choirPaths.Add(path);
        }
        CreateChoirWindow().ShowDialog();
    }

    Window CreateChoirWindow()
    {
        var root=new DockPanel{Margin=new Thickness(14)};
        var dialog=AppDialogs.Create(this,"Хор",root,(int)Math.Clamp(ActualWidth-60,620,1560),(int)Math.Clamp(ActualHeight-60,480,960));
        dialog.Tag="ChoirWindow";
        var bar=new WrapPanel();
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var hint=Text(T("Двойной щелчок по карточке — на экран. Стрелки под песней меняют начальный слайд.",
            "Подвійне клацання картки — на екран. Стрілки під піснею змінюють початковий слайд."),true);
        DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);
        var panel=new UniformGrid{Columns=3,VerticalAlignment=VerticalAlignment.Top};
        var scroll=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var empty=Text(T("Выберите песни из очереди или добавьте файлы с компьютера.","Виберіть пісні з черги або додайте файли з комп’ютера."));
        empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;
        var host=new Grid();host.Children.Add(scroll);host.Children.Add(empty);root.Children.Add(host);
        var entries=new Dictionary<string,Action>(StringComparer.OrdinalIgnoreCase);
        var count=Text("");
        bool closed=false;
        void LayoutCards()
        {
            int columns=Math.Clamp((int)(scroll.ActualWidth/350),1,3);
            panel.Columns=Math.Min(columns,Math.Max(1,panel.Children.Count));
            var height=Math.Clamp(Math.Floor(scroll.ActualHeight/2),246,440);
            foreach(FrameworkElement item in panel.Children)item.Height=height-10;
            empty.Visibility=entries.Count==0?Visibility.Visible:Visibility.Collapsed;
            count.Text=T("Песен: ","Пісень: ")+entries.Count;
        }
        void Remove(string path)
        {
            if(!entries.Remove(path,out var release))return;
            release();choirPaths.RemoveAll(p=>p.Equals(path,StringComparison.OrdinalIgnoreCase));
            choirStarts.Remove(path);LayoutCards();
        }

        void Add(string path)
        {
            if(closed||entries.ContainsKey(path)||!LibraryService.Supported(path))return;
            if(!choirPaths.Contains(path,StringComparer.OrdinalIgnoreCase))choirPaths.Add(path);
            var life=new CancellationTokenSource();
            var token=life.Token;
            var content=new DockPanel();
            var border=new Border{Child=content,Background=surface,BorderBrush=muted,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(7),Margin=new Thickness(5),Padding=new Thickness(9)};
            var header=new DockPanel();
            var remove=Button("×",()=>Remove(path));remove.ToolTip=T("Убрать из хора","Прибрати з хору");
            remove.Padding=new Thickness(7,1,7,1);DockPanel.SetDock(remove,Dock.Right);header.Children.Add(remove);
            var title=Text(Path.GetFileNameWithoutExtension(path),true);title.TextWrapping=TextWrapping.NoWrap;
            title.TextTrimming=TextTrimming.CharacterEllipsis;header.Children.Add(title);
            DockPanel.SetDock(header,Dock.Top);content.Children.Add(header);
            var controls=new DockPanel();
            DockPanel.SetDock(controls,Dock.Bottom);content.Children.Add(controls);
            var picture=new Image{Stretch=Stretch.Uniform,IsHitTestVisible=false};
            var cover=new Button{Content=picture,Tag="ChoirCard",IsEnabled=false,Padding=new Thickness(0),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            System.Windows.Automation.AutomationProperties.SetName(cover,title.Text);
            var words=Text(T("Подготовка…","Підготовка…"));
            words.FontWeight=FontWeights.SemiBold;words.TextWrapping=TextWrapping.NoWrap;words.TextTrimming=TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(words,Dock.Bottom);content.Children.Add(words);
            content.Children.Add(cover);panel.Children.Add(border);
            PresenterDocument? document=null;
            DateTime changed=default;int start=0;
            string[] lines=[];
            var label=Text("");label.VerticalAlignment=VerticalAlignment.Center;
            var back=Button("‹",()=>{});var next=Button("›",()=>{});
            back.Click+=(_,_)=>Choose(start-1);next.Click+=(_,_)=>Choose(start+1);
            var preview=Button(T("В докладчик","У доповідач"),()=>Use(false));preview.Tag="ChoirPreview";
            back.Tag="ChoirBack";next.Tag="ChoirNext";
            DockPanel.SetDock(preview,Dock.Right);controls.Children.Add(preview);
            controls.Children.Add(back);controls.Children.Add(next);controls.Children.Add(label);
            preview.IsEnabled=back.IsEnabled=next.IsEnabled=false;
            void Choose(int index,bool manual=true)
            {
                if(document==null||index<0||index>=document.Slides.Count)return;
                var page=manual?index:0;
                try{picture.Source=SlideBitmap.Source(document.Slides[page],640);}
                catch(Exception error)when(manual)
                {
                    hint.Text=T("Не удалось прочитать слайд. ","Не вдалося прочитати слайд. ")+error.Message;
                    return;
                }
                start=index;
                if(manual)choirStarts[path]=(changed,start);
                back.IsEnabled=start>0;next.IsEnabled=start+1<document.Slides.Count;
                label.Text=$"{start+1} / {document.Slides.Count}";
                var text=lines.ElementAtOrDefault(start)?.Trim();
                words.Text=string.IsNullOrEmpty(text)?T("Проверьте начальный слайд","Перевірте початковий слайд"):BibleSlides.Flat(text);
                words.ToolTip=words.Text;
                cover.ToolTip=T("На экран со слайда ","На екран зі слайда ")+(start+1);
            }
            void Use(bool send)
            {
                if(document==null||token.IsCancellationRequested||closingWindow||testPreviewActive)return;
                if(!File.Exists(path)||File.GetLastWriteTimeUtc(path)!=changed)
                {
                    Remove(path);Add(path);LayoutCards();
                    hint.Text=T("Файл изменился. Проверьте карточку ещё раз.","Файл змінився. Перевірте картку ще раз.");
                    return;
                }
                try
                {
                    presenterOpenCancel?.Cancel();
                    var ready=document;
                    StyleSong(ready,state.ActiveProjection);
                    ActivatePresentation(path,ready,start);
                    document=null;
                    dialog.Close();
                    if(send){if(videoScreen!=null)HideVideo();SendToOutput();}
                }
                catch(Exception error)
                {
                    if(ReferenceEquals(document,presenterDocument))document=null;
                    ReportError(T("Не удалось открыть песню","Не вдалося відкрити пісню"),error);
                }
            }
            void Project(object sender,MouseButtonEventArgs e)
            {
                if(e.ChangedButton!=MouseButton.Left||!cover.IsEnabled)return;
                e.Handled=true;Use(true);
            }
            cover.MouseDoubleClick+=Project;
            title.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2)Project(title,e);};
            words.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2)Project(words,e);};
            entries.Add(path,()=>{
                life.Cancel();life.Dispose();picture.Source=null;
                document?.Archive?.Dispose();document=null;panel.Children.Remove(border);
            });
            async Task Prepare()
            {
                PresenterDocument? pending=null;
                try
                {
                    await choirLoader.WaitAsync(token);
                    try
                    {
                        if(!File.Exists(path))throw new FileNotFoundException();
                        changed=File.GetLastWriteTimeUtc(path);
                        pending=await PresentationLoader.OpenAsync(path,Path.Combine(store.DirectoryPath,"presentation-cache"),token);
                        token.ThrowIfCancellationRequested();
                        if(Comparison.SongComparison.Supported(path))
                        {
                            try
                            {
                                lines=path.EndsWith(".ppt",StringComparison.OrdinalIgnoreCase)
                                    ?await PresentationLoader.LegacyNotesAsync(path,token,slideText:true)
                                    :await Task.Run(()=>Telegram.PresentationComparison.ReadSlides(path,token),token);
                                if(lines.Length!=pending.Slides.Count||lines.Any(t=>t.Length>65536)||lines.Sum(t=>(long)t.Length)>1_000_000)lines=[];
                            }
                            catch(Exception ex)when(ex is not OperationCanceledException){lines=[];}
                        }
                        token.ThrowIfCancellationRequested();
                        if(lines.Length>0&&lines.Any(t=>!string.IsNullOrWhiteSpace(t)))pending.SongLines=lines;
                        document=pending;pending=null;
                        var index=choirStarts.TryGetValue(path,out var saved)&&saved.Changed==changed?saved.Slide:ChoirStart(lines,path);
                        Choose(Math.Clamp(index,0,document.Slides.Count-1),false);
                        preview.IsEnabled=cover.IsEnabled=true;
                    }
                    finally{choirLoader.Release();}
                }
                catch(OperationCanceledException)when(token.IsCancellationRequested){}
                catch(Exception ex)
                {
                    if(!token.IsCancellationRequested)
                    {
                        words.Text=T("Файл недоступен","Файл недоступний");words.ToolTip=ex.Message;
                        border.BorderBrush=Brushes.IndianRed;
                    }
                }
                finally{pending?.Archive?.Dispose();}
            }
            _=Prepare();
        }

        var fromQueue=Button(T("Из очереди","З черги"),()=>{});
        fromQueue.Tag="ChoirQueue";
        fromQueue.Click+=(_,_)=>{
            var menu=new ContextMenu{PlacementTarget=fromQueue,Placement=PlacementMode.Bottom};
            foreach(var path in state.SongQueue.Where(LibraryService.Supported).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var item=new MenuItem{Header=Path.GetFileNameWithoutExtension(path),IsCheckable=true,IsChecked=entries.ContainsKey(path),StaysOpenOnClick=true};
                item.Click+=(_,_)=>{if(item.IsChecked)Add(path);else Remove(path);LayoutCards();};
                menu.Items.Add(item);
            }
            if(menu.Items.Count==0)menu.Items.Add(new MenuItem{Header=T("Очередь пуста","Черга порожня"),IsEnabled=false});
            menu.IsOpen=true;
        };
        bar.Children.Add(fromQueue);
        bar.Children.Add(Button(T("Добавить файлы…","Додати файли…"),()=>{
            var files=new OpenFileDialog{Multiselect=true,Filter="PowerPoint, PDF|*.pptx;*.ppt;*.pdf"};
            if(files.ShowDialog(dialog)!=true)return;
            foreach(var path in files.FileNames)Add(path);
            LayoutCards();
        }));
        bar.Children.Add(Button(T("Очистить","Очистити"),()=>{foreach(var path in entries.Keys.ToArray())Remove(path);}));
        bar.Children.Add(Button(T("Закрыть","Закрити"),dialog.Close));bar.Children.Add(count);
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}};
        scroll.SizeChanged+=(_,_)=>LayoutCards();
        dialog.Loaded+=(_,_)=>{foreach(var path in choirPaths.ToArray())Add(path);LayoutCards();};
        dialog.Closed+=(_,_)=>{closed=true;foreach(var release in entries.Values)release();entries.Clear();};
        return dialog;
    }
}
