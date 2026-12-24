// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    string SongDestination=>string.IsNullOrWhiteSpace(state.SongExportDirectory)?Path.Combine(MaterialDirectory,"Песни"):state.SongExportDirectory;
    ComboBox SongFontPicker(string tag,string label)
    {
        var picker=new ComboBox{Tag=tag,Margin=new Thickness(3),MaxDropDownHeight=310,IsTextSearchEnabled=true};
        System.Windows.Automation.AutomationProperties.SetName(picker,label);
        return picker;
    }

    void LoadSongFonts(ComboBox picker,SongTemplate template)
    {
        var names=Fonts.SystemFontFamilies.Select(f=>f.Source).Where(ProjectionProfile.ValidFont)
            .Append(template.Font).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        if(template.Sample!=null)names.Insert(0,T("Как в образце PPTX","Як у зразку PPTX"));
        picker.ItemsSource=names;
        picker.SelectedIndex=template.Sample!=null&&!template.OverrideSampleFont?0:
            names.FindIndex(n=>n.Equals(template.Font,StringComparison.OrdinalIgnoreCase));
    }

    static SongTemplate WithSongFont(SongTemplate style,ComboBox picker)
    {
        if(style.Sample!=null&&picker.SelectedIndex==0)return style with{OverrideSampleFont=false};
        if(picker.SelectedItem is not string face||!ProjectionProfile.ValidFont(face))return style;
        return style with{Font=face,OverrideSampleFont=style.Sample!=null};
    }

    ComboBox TemplatePicker(bool key)
    {
        var templates=state.SongTemplates.Where(x=>x.Key==key).ToList();
        return new ComboBox{Tag=key?"SongKey":"SongHall",ItemsSource=templates,Margin=new Thickness(3),
            SelectedItem=templates.First(x=>x.Id==(key?state.KeyTemplate:state.HallTemplate))};
    }
    Grid SongColumns(params FrameworkElement[] children)
    {
        var grid=new Grid();
        for(int i=0;i<children.Length;i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());Grid.SetColumn(children[i],i);grid.Children.Add(children[i]);
        }
        return grid;
    }
    // The isolated preview goes through the same PowerPoint renderer as a file opened from the queue.
    async Task PreviewGeneratedSong(ContentControl target,SongInput item,SongTemplate template,CancellationToken token)
    {
        string path=Path.Combine(store.DirectoryPath,"~$preview-"+Guid.NewGuid().ToString("N")+".pptx");
        PresenterDocument? doc=null;
        bool attached=false;
        try
        {
            var pages=await Task.Run(async()=>{
                var song=await item.Read(token);
                using var deck=new SongDeck(template);return deck.Save(path,song,token);
            },token);
            doc=await PresentationLoader.OpenAsync(path,Path.Combine(store.DirectoryPath,"presentation-cache"),token);
            token.ThrowIfCancellationRequested();
            if(!target.IsLoaded)return;
            if(doc.Slides.Count!=pages.Count)throw new InvalidDataException(T("Не все слайды открылись в предпросмотре.","У перегляді відкрилися не всі слайди."));
            var picture=new Image{Height=215,Stretch=Stretch.Uniform,Tag="SongPreviewImage"};
            var info=Text("",true);var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
            int index=0;
            Button prev=null!,next=null!;prev=Button("←",()=>Show(index-1));next=Button("→",()=>Show(index+1));
            void Show(int i)
            {
                index=Math.Clamp(i,0,pages.Count-1);var page=pages[index];
                picture.Source=SlideBitmap.Source(doc.Slides[index],960);
                info.Text=$"{index+1} / {pages.Count}    ·    {template.Name}"+
                    (page.Label==""?"":"    ·    "+page.Label)+(page.Note==""?"":T("    ·    Заметка","    ·    Нотатка"));
                prev.IsEnabled=index>0;next.IsEnabled=index+1<pages.Count;
            }
            buttons.Children.Add(prev);buttons.Children.Add(info);buttons.Children.Add(next);
            var view=Stack(picture,buttons);Show(0);
            view.Unloaded+=(_,_)=>doc.Archive?.Dispose();
            target.Content=view;attached=true;
        }
        finally
        {
            if(!attached)doc?.Archive?.Dispose();
            try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    void SongWorkbench(string[]? selected=null)
    {
        bool write=selected==null;
        var panel=new StackPanel{Tag="SongWorkbench",Margin=new Thickness(12)};
        var header=new DockPanel();
        var back=Button(T("Назад","Назад"),Presenter);DockPanel.SetDock(back,Dock.Right);header.Children.Add(back);
        header.Children.Add(new TextBlock{Text=write?T("Песня из текста","Пісня з тексту"):T("Преобразование песен","Перетворення пісень"),
            VerticalAlignment=VerticalAlignment.Center,Style=(Style)FindResource("SectionHeading")});
        panel.Children.Add(header);
        var fields=new StackPanel();panel.Children.Add(fields);
        var title=new TextBox{Tag="SongTitle",Margin=new Thickness(3),MaxLength=145};
        var lyrics=new TextBox{Tag="SongLyrics",Height=173,Margin=new Thickness(3),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxLength=1000000};
        var inputList=new ListBox{Tag="SongInputs",Height=126,Margin=new Thickness(3),SelectionMode=SelectionMode.Extended};
        var inputs=new List<SongInput>();
        var count=Text("",true);var statusLine=Text("",true);statusLine.Tag="SongStatus";
        var preview=new ContentControl{Tag="SongPreview",HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var results=new StackPanel();
        var folder=Text(SongDestination,true);folder.ToolTip=SongDestination;
        var life=CancellationTokenSource.CreateLinkedTokenSource(preparationLifetime.Token);
        CancellationTokenSource? operation=null;
        var cancel=Button(T("Остановить","Зупинити"),()=>operation?.Cancel());cancel.Visibility=Visibility.Collapsed;
        panel.Unloaded+=(_,_)=>{life.Cancel();life.Dispose();};
        void RefreshInputs()
        {
            inputList.ItemsSource=inputs.ToList();inputList.SelectedIndex=inputs.Count==0?-1:0;
            count.Text=T("К обработке · ","До обробки · ")+inputs.Count;
        }
        void AddFiles(IEnumerable<SongInput> entries)
        {
            var exists=inputs.Select(x=>x.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            inputs.AddRange(entries.Where(x=>exists.Add(x.File)));RefreshInputs();preview.Content=null;
        }
        async Task Work(Func<CancellationToken,Task> action)
        {
            if(operation!=null||!panel.IsLoaded)return;
            using var scope=operation=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            fields.IsEnabled=false;cancel.Visibility=Visibility.Visible;statusLine.Text="";preview.Content=null;
            try{await action(scope.Token);}
            catch(OperationCanceledException){statusLine.Text=T("Остановлено","Зупинено");}
            catch(Exception error){statusLine.Text=error.Message;ShowNotice(NoticeLevel.Warning,T("Проверьте песню","Перевірте пісню"),error.Message);}
            finally{operation=null;cancel.Visibility=Visibility.Collapsed;fields.IsEnabled=true;}
        }
        if(write)
        {
            fields.Children.Add(Text(T("Название песни","Назва пісні"),true));fields.Children.Add(title);
            fields.Children.Add(Text(T("Разделяйте куплеты пустой строкой. Заголовки «Куплет 1», «Припев» и «Приспів» распознаются автоматически.",
                "Відділяйте куплети порожнім рядком. Заголовки «Куплет 1», «Припев» і «Приспів» розпізнаються автоматично."),true));
            fields.Children.Add(lyrics);
        }
        else
        {
            var tools=new WrapPanel();
            tools.Children.Add(Button(T("+ Файлы","+ Файли"),()=>{
                var choose=new OpenFileDialog{Filter="PowerPoint|*.pptx;*.ppt",Multiselect=true};
                if(choose.ShowDialog(this)==true)AddFiles(choose.FileNames.Select(p=>new SongInput(Path.GetFileNameWithoutExtension(p),p)));
            }));
            tools.Children.Add(Button(T("+ Папка","+ Папка"),()=>{
                var choose=new OpenFolderDialog{Title=T("Папка с песнями и подпапками","Папка з піснями та підпапками")};
                if(choose.ShowDialog(this)!=true)return;
                var root=choose.FolderName;var dest=SongDestination;
                _=Work(async token=>{statusLine.Text=T("Читаю папку…","Читаю папку…");
                    var files=await Task.Run(()=>SongBatch.FromFolder(root,dest,token),token);
                    AddFiles(files);statusLine.Text=files.Length==0?T("Презентации не найдены","Презентацій не знайдено"):"";});
            }));
            tools.Children.Add(Button(T("Убрать выбранные","Прибрати вибрані"),()=>{
                var picked=inputList.SelectedItems.OfType<SongInput>().ToHashSet();inputs.RemoveAll(picked.Contains);RefreshInputs();preview.Content=null;
            }));
            tools.Children.Add(count);fields.Children.Add(tools);fields.Children.Add(inputList);
            AddFiles(selected!.Select(p=>new SongInput(Path.GetFileNameWithoutExtension(p),p)));
        }
        var hall=TemplatePicker(false);var key=TemplatePicker(true);
        fields.Children.Add(SongColumns(Text(T("Шаблон зала","Шаблон зали"),true),Text(T("Шаблон хромакея","Шаблон хромакею"),true)));
        fields.Children.Add(SongColumns(hall,key));
        var hallLabel=T("Шрифт для зала","Шрифт для зали");
        var keyLabel=T("Шрифт для хромакея","Шрифт для хромакею");
        var hallFont=SongFontPicker("SongHallFont",hallLabel);
        var keyFont=SongFontPicker("SongKeyFont",keyLabel);
        fields.Children.Add(SongColumns(Text(hallLabel,true),Text(keyLabel,true)));
        fields.Children.Add(SongColumns(hallFont,keyFont));
        fields.Children.Add(Text(T("Выбор действует для этого преобразования. Постоянный шрифт задаётся в настройках шаблонов песен.",
            "Вибір діє для цього перетворення. Постійний шрифт задається в налаштуваннях шаблонів пісень."),true));
        LoadSongFonts(hallFont,(SongTemplate)hall.SelectedItem);
        LoadSongFonts(keyFont,(SongTemplate)key.SelectedItem);
        SongTemplate SelectedStyle(ComboBox selector)=>WithSongFont((SongTemplate)selector.SelectedItem,selector==hall?hallFont:keyFont);
        var folderRow=new DockPanel();
        var destination=Button(T("Папка результата…","Папка результату…"),()=>{
            var choose=new OpenFolderDialog();
            if(choose.ShowDialog(this)!=true)return;
            state.SongExportDirectory=choose.FolderName;folder.Text=SongDestination;folder.ToolTip=SongDestination;Persist();
        });
        DockPanel.SetDock(destination,Dock.Left);folderRow.Children.Add(destination);folderRow.Children.Add(folder);fields.Children.Add(folderRow);
        SongInput[] Sources()
        {
            if(write)return [new(SongBatch.SafeName(title.Text),null,lyrics.Text)];
            if(inputs.Count==0)throw new InvalidOperationException(T("Добавьте песни или папку.","Додайте пісні або папку."));
            return inputs.ToArray();
        }
        var actions=new WrapPanel();
        var choice=Options([T("Обе версии","Обидві версії"),T("Зал","Зала"),"Хромакей"],0);
        choice.Tag="SongTargets";actions.Children.Add(choice);
        if(state.SendPairedSongs&&TransferReady)
        {
            var hint=Text(state.ComparisonPrimary?T("При создании пары титры получит второй ПК.","Під час створення пари титри отримає другий ПК."):
                T("При создании пары версию для зала получит основной ПК.","Під час створення пари версію для зали отримає основний ПК."),true);
            fields.Children.Add(hint);
            choice.SelectionChanged+=(_,_)=>hint.Visibility=choice.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
        }
        var save=Button(write?T("Создать PPTX","Створити PPTX"):T("Преобразовать список","Перетворити список"),()=>_=Work(async token=>{
            var sources=Sources();var dest=SongDestination;
            SongTemplate[] templates=choice.SelectedIndex switch{1=>[SelectedStyle(hall)],2=>[SelectedStyle(key)],
                _=>[SelectedStyle(hall),SelectedStyle(key)]};
            results.Children.Clear();
            var progress=new Progress<(int Index,string Name)>(p=>{
                if(operation?.Token==token)statusLine.Text=$"{p.Index} / {sources.Length}    ·    {p.Name}";
            });
            var items=await Task.Run(()=>SongBatch.Run(sources,templates,dest,progress,token),token);
            if(closingWindow||!panel.IsLoaded)return;
            int errors=items.Count(r=>r.Error!=null);
            statusLine.Text=(token.IsCancellationRequested?T("Остановлено. ","Зупинено. "):"")+T("Создано файлов · ","Створено файлів · ")+(items.Count-errors)+
                (errors==0?"":T("    Ошибок · ","    Помилок · ")+errors);
            var list=new ListBox{Tag="SongResults",ItemsSource=items,MaxHeight=164,Margin=new Thickness(3),SelectedIndex=items.FindIndex(x=>x.File!=null)};
            results.Children.Add(list);
            var links=new WrapPanel();
            links.Children.Add(Button(T("В докладчик","До доповідача"),()=>{if(list.SelectedItem is SongResult{File:{} path})OpenPresenter(path);}));
            links.Children.Add(Button(T("В очередь","До черги"),()=>{if(list.SelectedItem is SongResult{File:{} path}){state.SongQueue.Add(path);RefreshQueue();Persist();}}));
            links.Children.Add(Button(T("В материалы","До матеріалів"),()=>{if(list.SelectedItem is SongResult{File:{} path})_=ImportMaterials([path],selectedCategory);}));
            links.Children.Add(Button(T("На другой ПК","На інший ПК"),()=>{if(list.SelectedItem is SongResult{File:{} path})_=SendMaterials([SongMaterial(path)]);}));
            results.Children.Add(links);
            var detail=Text("",true);results.Children.Add(detail);
            void Detail()=>detail.Text=list.SelectedItem is SongResult result?result.File??result.Error??"":"";
            list.SelectionChanged+=(_,_)=>Detail();Detail();
            _=Dispatcher.BeginInvoke(()=>results.BringIntoView());
            if(templates.Length==2)await SendPaired(items,token,statusLine);
        }));
        save.Tag="GeneratePptx";save.Style=(Style)FindResource("AccentButton");actions.Children.Add(save);
        void Preview(ComboBox selector)=>_=Work(async token=>{
            var input=inputList.SelectedItem as SongInput??Sources()[0];
            statusLine.Text=T("Готовлю предпросмотр…","Готую перегляд…");
            await PreviewGeneratedSong(preview,input,SelectedStyle(selector),token);
            statusLine.Text="";_=Dispatcher.BeginInvoke(()=>preview.BringIntoView());
        });
        actions.Children.Add(Button(T("Просмотр зала","Перегляд зали"),()=>Preview(hall)));
        actions.Children.Add(Button(T("Просмотр титров","Перегляд титрів"),()=>Preview(key)));
        fields.Children.Add(actions);panel.Children.Add(cancel);panel.Children.Add(statusLine);panel.Children.Add(preview);panel.Children.Add(results);
        void Dirty(){preview.Content=null;results.Children.Clear();statusLine.Text="";}
        lyrics.TextChanged+=(_,_)=>Dirty();title.TextChanged+=(_,_)=>Dirty();
        hall.SelectionChanged+=(_,_)=>{if(hall.SelectedItem is SongTemplate style)LoadSongFonts(hallFont,style);Dirty();};
        key.SelectionChanged+=(_,_)=>{if(key.SelectedItem is SongTemplate style)LoadSongFonts(keyFont,style);Dirty();};
        hallFont.SelectionChanged+=(_,_)=>Dirty();keyFont.SelectionChanged+=(_,_)=>Dirty();
        choice.SelectionChanged+=(_,_)=>results.Children.Clear();
        inputList.SelectionChanged+=(_,_)=>preview.Content=null;
        presenterOpenCancel?.Cancel();CloseSearch();center.Content=panel;workScroll.ScrollToTop();
        if(write)title.Focus();
    }
}
