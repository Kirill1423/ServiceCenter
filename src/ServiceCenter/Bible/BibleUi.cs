using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    BibleStore bible=null!;Grid biblePane=null!;ComboBox bibleTranslation=null!;ListBox bibleBook=null!,bibleChapter=null!;Viewbox biblePreview=null!;TextBox bibleReference=null!,bibleQuery=null!;CheckBox biblePhrase=null!;ListBox bibleVerses=null!;TextBlock bibleNotice=null!,bibleCount=null!;
    bool buildingBible,bibleSearchMode;int bibleSearchPage,bibleSearchTotal;string bibleQueryText="";CancellationTokenSource? bibleQueryCancel,bibleImportCancel;readonly DispatcherTimer bibleDelay=new(){Interval=TimeSpan.FromMilliseconds(250)};
    void InitBible(){bible=new BibleStore(store.DirectoryPath);bibleDelay.Tick+=(s,e)=>{bibleDelay.Stop();RunBibleSearch(0);};Closed+=(s,e)=>{bibleDelay.Stop();bibleQueryCancel?.Cancel();bibleImportCancel?.Cancel();};}
    UIElement BiblePane()
    {
        bibleQueryCancel?.Cancel();bibleDelay.Stop();
        buildingBible=true;biblePane=new Grid{Margin=new Thickness(6)};for(int i=0;i<11;i++)biblePane.RowDefinitions.Add(new RowDefinition{Height=i==4?new GridLength(1,GridUnitType.Star):GridLength.Auto});
        void Row(UIElement child,int row){Grid.SetRow(child,row);biblePane.Children.Add(child);}
        bibleTranslation=new ComboBox{Margin=new Thickness(3)};Row(bibleTranslation,7);
        bibleReference=new TextBox{Margin=new Thickness(3),ToolTip=T("Быт 1 4 · Ін 3:16–18 · Пс 22","Бут 1 4 · Ів 3:16–18 · Пс 22")};var reference=new DockPanel();var find=Button(T("Найти","Знайти"),FindBibleReference);DockPanel.SetDock(find,Dock.Right);reference.Children.Add(find);reference.Children.Add(bibleReference);Row(new StackPanel{Children={BibleSearchLabel(true),reference}},5);
        bibleQuery=new TextBox{Margin=new Thickness(3),Text=bibleQueryText,ToolTip=T("Слова в любом порядке; фраза в кавычках","Слова в будь-якому порядку; фраза в лапках")};bibleReference.Style=(Style)FindResource("SearchInput");bibleQuery.Style=(Style)FindResource("SearchInput");biblePhrase=new CheckBox{IsChecked=state.BibleExactPhrase,Content=T("Точная фраза","Точна фраза"),Foreground=fg,Margin=new Thickness(3)};Row(new StackPanel{Children={BibleSearchLabel(false),bibleQuery}},6);
        bibleBook=new ListBox{Margin=new Thickness(2),FontSize=state.FontSize,Background=surface,Foreground=fg};
        bibleChapter=new ListBox{Margin=new Thickness(2),FontSize=state.FontSize,Background=surface,Foreground=fg};
        var bookLabel=new FrameworkElementFactory(typeof(TextBlock));
        bookLabel.SetBinding(TextBlock.TextProperty,new Binding("Name"));
        bookLabel.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
        bibleBook.ItemTemplate=new DataTemplate{VisualTree=bookLabel};
        ScrollViewer.SetHorizontalScrollBarVisibility(bibleBook,ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(bibleChapter,ScrollBarVisibility.Disabled);
        Row(Text(T("Книга · глава · стих","Книга · розділ · вірш"),true),2);
        bibleNotice=new TextBlock{Foreground=muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3),FontSize=12,MaxHeight=48};Row(bibleNotice,3);
        bibleVerses=new ListBox{SelectionMode=SelectionMode.Extended,Margin=new Thickness(3),HorizontalContentAlignment=HorizontalAlignment.Stretch};ScrollViewer.SetHorizontalScrollBarVisibility(bibleVerses,ScrollBarVisibility.Disabled);VirtualizingPanel.SetIsVirtualizing(bibleVerses,true);VirtualizingPanel.SetVirtualizationMode(bibleVerses,VirtualizationMode.Recycling);
        bibleVerses.Background=surface;
        bibleVerses.Foreground=fg;
        bibleVerses.FontSize=state.FontSize;
        bibleVerses.AlternationCount=2;
        var label=new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty,new Binding("NumberedText"));
        label.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Reference"));
        label.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
        label.SetValue(FrameworkElement.MarginProperty,new Thickness(0,1,0,3));
        bibleVerses.ItemTemplate=new DataTemplate{VisualTree=label};
        var itemStyle=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5)));bibleVerses.ItemContainerStyle=itemStyle;bibleBook.ItemContainerStyle=itemStyle;bibleChapter.ItemContainerStyle=itemStyle;
        var navigation=new Grid{Tag="BibleColumns"};
        double books=state.BibleBookFraction, chapters=state.BibleChapterFraction;
        if(!(books>0 && chapters>0 && books+chapters<1)){books=.31;chapters=.15;}
        void Column(double weight,double min)=>navigation.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star),MinWidth=min});
        void Divider(int index)
        {
            navigation.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(6)});
            var split=new GridSplitter{ResizeDirection=GridResizeDirection.Columns,ResizeBehavior=GridResizeBehavior.PreviousAndNext,
                Background=bg,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
                Focusable=false,Cursor=Cursors.SizeWE,Tag="BibleDivider:"+index,ToolTip=T("Изменить ширину","Змінити ширину")};
            split.MouseEnter+=(_,_)=>split.Background=accent;
            split.MouseLeave+=(_,_)=>split.Background=bg;
            split.DragCompleted+=(_,e)=>
            {
                if(e.Canceled)return;
                navigation.UpdateLayout();
                var columns=navigation.ColumnDefinitions;
                double total=columns[0].ActualWidth+columns[2].ActualWidth+columns[4].ActualWidth;
                if(total<=0)return;
                state.BibleBookFraction=columns[0].ActualWidth/total;
                state.BibleChapterFraction=columns[2].ActualWidth/total;
                Schedule();
            };
            Grid.SetColumn(split,index);navigation.Children.Add(split);
        }
        Column(books,68);Divider(1);Column(chapters,48);Divider(3);Column(1-books-chapters,86);
        Grid.SetColumn(bibleChapter,2);Grid.SetColumn(bibleVerses,4);
        navigation.Children.Add(bibleBook);navigation.Children.Add(bibleChapter);navigation.Children.Add(bibleVerses);
        foreach(var list in new[]{bibleBook,bibleChapter,bibleVerses})list.PreviewMouseWheel+=BibleSingleWheel;
        Row(navigation,4);
        bibleCount=Text("");var actions=new WrapPanel();actions.Children.Add(Button("←",()=>NavigateBibleVerse(-1)));actions.Children.Add(Button("→",()=>NavigateBibleVerse(1)));actions.Children.Add(CommandButton("BibleSendCaption",()=>ShowBibleSelection(true)));actions.Children.Add(CommandButton("BibleClearCaption",()=>{if(videoScreen!=null)HideVideo();output?.Clear();}));actions.Children.Add(Button(T("Копировать","Копіювати"),CopyBible));var more=Button("⋯",()=>{});more.ContextMenu=BibleActionsMenu();more.Click+=(_,_)=>{more.ContextMenu.PlacementTarget=more;more.ContextMenu.IsOpen=true;};actions.Children.Add(more);bibleVerses.ContextMenu=BibleActionsMenu();Row(new StackPanel{Children={bibleCount,actions}},8);
        biblePreview=new Viewbox{Height=120,Stretch=Stretch.Uniform,Margin=new Thickness(3),ToolTip=T("Предпросмотр выбранного стиха","Передперегляд обраного вірша")};Row(biblePreview,9);
        Row(SpeechPane(),10);
        bibleTranslation.SelectionChanged+=(s,e)=>{if(buildingBible)return;state.BiblePrimary=(bibleTranslation.SelectedItem as BibleTranslation)?.Id;LoadBibleNavigation();speechRevision=-1;RefreshSpeech();Persist();};
        bibleBook.SelectionChanged+=(s,e)=>{if(buildingBible)return;state.BibleBook=(bibleBook.SelectedItem as BibleBook)?.Key??"";state.BibleChapter=1;state.BibleSelected=new(){1};LoadBibleNavigation();Persist();};
        bibleChapter.SelectionChanged+=(s,e)=>{if(buildingBible||bibleChapter.SelectedItem is not int chapter)return;state.BibleChapter=chapter;state.BibleSelected=new(){1};LoadBibleChapter();Persist();};
        bibleReference.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){if(TryFindBibleReference())ShowBibleSelection(true);e.Handled=true;}};
        bibleReference.TextChanged+=(s,e)=>{if(!buildingBible){bibleQueryCancel?.Cancel();bibleDelay.Stop();}};
        bibleQuery.TextChanged+=(s,e)=>{if(buildingBible)return;bibleQueryCancel?.Cancel();bibleQueryText=bibleQuery.Text;bibleDelay.Stop();bibleDelay.Start();};bibleQuery.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter){bibleDelay.Stop();RunBibleSearch(0,true);e.Handled=true;}};biblePhrase.Click+=(s,e)=>RunBibleSearch(0);
        bibleVerses.Loaded+=(sender,_)=>{if(sender is ListBox{SelectedItem: {} item} list)list.ScrollIntoView(item);};
        bibleVerses.SelectionChanged+=(s,e)=>{SaveBibleSelection();RefreshBiblePreview();};bibleVerses.MouseDoubleClick+=ShowClickedBibleVerse;
        var translations=bible.Translations();bibleTranslation.ItemsSource=translations;bibleTranslation.SelectedItem=translations.FirstOrDefault(t=>t.Id==state.BiblePrimary)??translations.FirstOrDefault();state.BiblePrimary=(bibleTranslation.SelectedItem as BibleTranslation)?.Id;buildingBible=false;LoadBibleNavigation();return biblePane;
    }
    Brush AccentTextBrush()
    {
        if(accent is not SolidColorBrush color)return Brushes.Black;
        return .2126*color.Color.R+.7152*color.Color.G+.0722*color.Color.B>145?Brushes.Black:Brushes.White;
    }
    static void BibleSingleWheel(object sender,MouseWheelEventArgs e)
    {
        static ScrollViewer? Scroll(DependencyObject node){if(node is ScrollViewer found)return found;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var result=Scroll(VisualTreeHelper.GetChild(node,i));if(result!=null)return result;}return null;}
        if(e.Delta==0||sender is not ListBox list||Scroll(list) is not {} viewer)return;
        if(e.Delta<0)viewer.LineDown();else viewer.LineUp();e.Handled=true;
    }
    void ShowClickedBibleVerse(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject source)return;
        if(ItemsControl.ContainerFromElement(bibleVerses,source) is not ListBoxItem item||item.Content is not BibleRow row)return;
        if(bibleVerses.SelectedItems.Count!=1||!ReferenceEquals(bibleVerses.SelectedItem,row))
        {
            bibleVerses.SelectedItems.Clear();bibleVerses.SelectedItem=row;
        }
        ShowBibleSelection(true);e.Handled=true;
    }
    List<BibleTranslation> CurrentTranslations()=>bibleTranslation?.ItemsSource as List<BibleTranslation>??bible.Translations();
    void RefreshBiblePreview()
    {
        if(buildingBible||biblePreview==null)return;
        var row=SelectedBibleRows().FirstOrDefault();
        if(row==null){biblePreview.Child=null;return;}
        try
        {
            var primary=CurrentTranslations().FirstOrDefault(t=>t.Id==state.BiblePrimary);
            if(primary==null)return;
            var secondary=CurrentTranslations().FirstOrDefault(t=>t.Id==state.BibleSecondary);
            biblePreview.Child=BibleSlides.Create(new[]{row},primary,secondary,state).Slides.FirstOrDefault();
        }
        catch(Exception){biblePreview.Child=null;}
    }
    void LoadBibleNavigation()
    {
        buildingBible=true;try{var books=state.BiblePrimary==null?new List<BibleBook>():bible.Books(state.BiblePrimary);bibleBook.ItemsSource=books;bibleBook.SelectedItem=books.FirstOrDefault(b=>b.Key==state.BibleBook)??books.FirstOrDefault();var book=bibleBook.SelectedItem as BibleBook;if(book!=null){state.BibleBook=book.Key;state.BibleChapter=Math.Clamp(state.BibleChapter,1,book.Chapters);bibleChapter.ItemsSource=Enumerable.Range(1,book.Chapters).ToArray();bibleChapter.SelectedItem=state.BibleChapter;bibleChapter.ScrollIntoView(state.BibleChapter);bibleBook.ScrollIntoView(book);bibleReference.Text=book.Name+" "+state.BibleChapter;}else bibleChapter.ItemsSource=null;bool enabled=book!=null;foreach(var control in new Control[]{bibleReference,bibleQuery,biblePhrase})control.IsEnabled=enabled;}finally{buildingBible=false;}LoadBibleChapter();
    }
    void LoadBibleChapter(){bibleQueryCancel?.Cancel();bibleSearchMode=false;if(state.BiblePrimary==null){ShowBibleRows(new());bibleNotice.Text=T("Подключите перевод в настройках Библии","Підключіть переклад у налаштуваннях Біблії");return;}ShowBibleRows(bible.Chapter(state.BiblePrimary,state.BibleBook,state.BibleChapter));bibleNotice.Text=(bibleTranslation.SelectedItem as BibleTranslation)?.Warning!=""?T("В описании модуля есть замечания — см. настройки Библии","В описі модуля є зауваження — див. налаштування Біблії"):"";}
    List<BibleRow> MakeBibleRows(IEnumerable<BibleVerse> verses)
    {
        var books=state.BiblePrimary==null?new List<BibleBook>():bible.Books(state.BiblePrimary);var secondary=new Dictionary<(string,int),Dictionary<int,string>>();return verses.Select(v=>{string other="";if(state.BibleSecondary!=null&&state.BibleParallel){var place=(v.Book,v.Chapter);if(!secondary.TryGetValue(place,out var chapter))secondary[place]=chapter=bible.Chapter(state.BibleSecondary,v.Book,v.Chapter).ToDictionary(x=>x.Number,x=>x.Text);other=chapter.GetValueOrDefault(v.Number,"");}string name=books.FirstOrDefault(b=>b.Key==v.Book)?.Name??BibleBooks.Name(v.Book);return new BibleRow(v,name+" "+v.Chapter+":"+v.Number,v.Text,other);}).ToList();
    }
    void ShowBibleRows(List<BibleVerse> rows)
    {
        bool previous=buildingBible;buildingBible=true;try{var items=MakeBibleRows(rows);bibleVerses.ItemsSource=items;bibleVerses.SelectedItems.Clear();foreach(var row in items.Where(r=>r.Verse.Book==state.BibleBook&&r.Verse.Chapter==state.BibleChapter&&state.BibleSelected.Contains(r.Verse.Number)))bibleVerses.SelectedItems.Add(row);if(bibleVerses.SelectedItems.Count==0&&items.Count>0)bibleVerses.SelectedIndex=0;}finally{buildingBible=previous;}UpdateBibleCount();RefreshBiblePreview();
    }
    void SaveBibleSelection()
    {
        if(buildingBible)return;var rows=SelectedBibleRows();if(rows.Count>0){state.BibleBook=rows[0].Verse.Book;state.BibleChapter=rows[0].Verse.Chapter;state.BibleSelected=rows.Where(r=>r.Verse.Book==state.BibleBook&&r.Verse.Chapter==state.BibleChapter).Select(r=>r.Verse.Number).ToList();state.BibleSelection=rows.Select(r=>new BiblePlace(r.Verse.Book,r.Verse.Chapter,r.Verse.Number)).ToList();Schedule();}UpdateBibleCount();
    }
    List<BibleRow> SelectedBibleRows()=>bibleVerses?.SelectedItems.OfType<BibleRow>().OrderBy(r=>((IEnumerable<BibleRow>)bibleVerses.ItemsSource).ToList().IndexOf(r)).ToList()??new();
    void UpdateBibleCount(){if(bibleCount!=null)bibleCount.Text=(bibleSearchMode?$"{bibleSearchPage*100+1}–{Math.Min((bibleSearchPage+1)*100,bibleSearchTotal)} / {bibleSearchTotal} · ":"")+T("Выбрано: ","Вибрано: ")+(bibleVerses?.SelectedItems.Count??0);}
    void FindBibleReference()=>TryFindBibleReference();
    bool TryFindBibleReference()
    {
        bibleQueryCancel?.Cancel();bibleDelay.Stop();
        if(state.BiblePrimary==null)return false;try{var place=BibleReference.Parse(bibleReference.Text,bible.Books(state.BiblePrimary));state.BibleBook=place.Book.Key;state.BibleChapter=place.Chapter;state.BibleSelected=bible.Chapter(state.BiblePrimary,place.Book.Key,place.Chapter).Where(v=>v.Number>=place.First&&v.Number<=place.Last).Select(v=>v.Number).ToList();if(state.BibleSelected.Count==0)throw new InvalidDataException(T("Стих не найден","Вірш не знайдено"));LoadBibleNavigation();SaveBibleSelection();if(bibleVerses.SelectedItem!=null)bibleVerses.ScrollIntoView(bibleVerses.SelectedItem);Persist();return true;}catch(Exception e){bibleVerses.SelectedItems.Clear();bibleNotice.Text=e.Message;return false;}
    }
    async void RunBibleSearch(int page,bool send=false)
    {
        if(state.BiblePrimary==null)return;bibleQueryCancel?.Cancel();if(string.IsNullOrWhiteSpace(bibleQuery.Text)){LoadBibleChapter();return;}var cancellation=bibleQueryCancel=new();var input=bibleQuery;string translation=state.BiblePrimary,query=bibleQuery.Text;bool phrase=biblePhrase.IsChecked==true;
        try{var result=await Task.Run(()=>bible.Search(translation,query,phrase,page,cancellation.Token));if(cancellation.IsCancellationRequested||!IsLoaded||!ReferenceEquals(input,bibleQuery))return;bibleSearchMode=true;bibleSearchPage=page;bibleSearchTotal=result.Total;ShowBibleRows(result.Rows);bibleNotice.Text=result.Total==0?T("Совпадений нет","Збігів немає"):T("Enter — первый результат на экран","Enter — перший результат на екран");if(send&&result.Rows.Count>0){bibleVerses.SelectedItems.Clear();bibleVerses.SelectedIndex=0;ShowBibleSelection(true);}}catch(OperationCanceledException){}catch(Exception e){bibleNotice.Text=e.Message;}
    }
    void BiblePage(int direction)
    {
        if(bibleSearchMode){int page=bibleSearchPage+direction;if(page>=0&&page*100<bibleSearchTotal)RunBibleSearch(page);return;}if(bibleBook.SelectedItem is not BibleBook book)return;int chapter=state.BibleChapter+direction;if(chapter>=1&&chapter<=book.Chapters){state.BibleChapter=chapter;state.BibleSelected=new(){1};LoadBibleNavigation();Persist();}
    }
    string BibleCopyText(IReadOnlyList<BibleRow> rows)=>string.Join(Environment.NewLine+Environment.NewLine,rows.Select(r=>r.Reference+Environment.NewLine+r.Primary));
    void CopyBible(){var rows=SelectedBibleRows();if(rows.Count==0)return;try{Clipboard.SetText(BibleCopyText(rows));status.Text=T("Стихи скопированы","Вірші скопійовано");}catch(Exception e){status.Text=e.Message;}}
    void ShowBibleSelection(bool send)
    {
        if(send&&testPreviewActive){status.Text=T("Тестовый просмотр: вывод в зал заблокирован","Тестовий перегляд: виведення до залу заблоковано");return;}
        var rows=SelectedBibleRows();if(rows.Count==0){status.Text=T("Выберите стихи","Оберіть вірші");return;}SaveBibleSelection();StageBible(rows,send);
    }
    void StageBible(IReadOnlyList<BibleRow> rows,bool send)
    {
        try{presenterOpenCancel?.Cancel();var translations=CurrentTranslations();var primary=translations.FirstOrDefault(t=>t.Id==state.BiblePrimary);if(primary==null)return;var second=translations.FirstOrDefault(t=>t.Id==state.BibleSecondary);var document=BibleSlides.Create(rows,primary,second,state);
            bool reuse=state.BiblePreviewActive&&ReferenceEquals(visiblePresenterDocument,presenterDocument)&&
                presenterDocument!=null&&mode=="presenter"&&center.Content is Grid{Tag:"PresenterSlides"}&&
                presenterHeading?.IsLoaded==true&&presenterThumbnails?.Parent==center.Content;
            stagedVerseKey=rows.Count==1?FrameKey(rows[0],0):null;
            presentedBibleRows=rows.ToList();presenterDocument?.Archive?.Dispose();ResetPresentationFrames();presenterDocument=document;previewSlide=0;thumbnailCache.Clear();state.OpenSong=null;state.BiblePreviewActive=true;if(queueList.Items.OfType<Song>().Any(song=>song.Active))RefreshQueue();presentationTitle=rows[0].Reference+(rows.Count>1?$" · {rows.Count} "+T("стихов","віршів"):"");RememberStage(new MaterialItem{Kind=MaterialKind.Scripture,Title=presentationTitle,Translation=primary.Id,
            Places=rows.Select(r=>new BiblePlace(r.Verse.Book,r.Verse.Chapter,r.Verse.Number)).ToList(),
            ReceivedVerses=rows.Select(r=>new MaterialVerse(r.Reference,r.Primary)).ToArray()});
            if(mode!="presenter")Switch("presenter");
            else if(reuse)ReplaceScriptureView(document);
            else Presenter();
            if(send)SendToOutput();
            Schedule();}catch(Exception e){ReportError(T("Не удалось подготовить стихи","Не вдалося підготувати вірші"),e);}
    }
    void RestoreBiblePreview(){if(state.BiblePrimary==null)return;var verses=state.BibleSelection.Select(p=>bible.Verse(state.BiblePrimary,p.Book,p.Chapter,p.Verse)).OfType<BibleVerse>().ToList();if(verses.Count>0)StageBible(MakeBibleRows(verses),false);}
    void SaveBiblePresentation(){if(presenterDocument==null||!state.BiblePreviewActive)return;var dialog=new SaveFileDialog{Filter="PowerPoint|*.pptx",FileName="Стихи.pptx",DefaultExt=".pptx"};if(dialog.ShowDialog(this)!=true)return;try{DeckFactory.FromPages(dialog.FileName,presenterDocument);status.Text=T("Презентация стихов сохранена","Презентацію віршів збережено");}catch(Exception e){status.Text=e.Message;}}
    void BibleCompare()
    {
        var rows=SelectedBibleRows();
        if(rows.Count==0)return;
        var translations=bible.Translations();
        var primary=translations.FirstOrDefault(t=>t.Id==state.BiblePrimary);
        var second=translations.FirstOrDefault(t=>t.Id==state.BibleSecondary&&t.Id!=state.BiblePrimary);
        if(!state.BibleParallel||second==null){BibleManager();return;}
        var body=new StackPanel();
        foreach(var row in MakeBibleRows(rows.Select(r=>r.Verse)))
        {
            var grid=new Grid();grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());
            var left=Stack(Text(row.Reference),Text(row.Primary));
            var right=Stack(Text(row.Reference),Text(row.Secondary==""?T("Нет отдельного стиха в этом переводе","Немає окремого вірша в цьому перекладі"):row.Secondary));
            Grid.SetColumn(right,1);grid.Children.Add(left);grid.Children.Add(right);body.Children.Add(grid);
        }
        var names=new Grid();names.ColumnDefinitions.Add(new());names.ColumnDefinitions.Add(new());
        names.Children.Add(Text(primary?.ToString()??""));
        var rightTitle=Text(second.ToString());Grid.SetColumn(rightTitle,1);names.Children.Add(rightTitle);
        var comparison=Stack(Text(T("Сравнение переводов — только оператору","Порівняння перекладів — лише оператору")),
            Text(T("Нумерация стихов в переводах может отличаться.","Нумерація віршів у перекладах може відрізнятися."),true),
            names,body,Button(T("Предпросмотр выбранных стихов","Передперегляд вибраних віршів"),()=>ShowBibleSelection(false)));
        comparison.Tag="BibleCompare";center.Content=comparison;
    }
    bool HandleBibleKey(KeyEventArgs e)
    {
        if(biblePane?.IsKeyboardFocusWithin!=true&&center.Content is not FrameworkElement{Tag:"BibleCompare"})return false;
        if(MatchesBinding(state.SendKey,e)){ShowBibleSelection(true);return true;}
        if(IsTextEditing(e.OriginalSource as DependencyObject))return false;
        if(MatchesBinding(state.NextKey,e)){NavigateBibleVerse(1);return true;}
        if(MatchesBinding(state.PreviousKey,e)){NavigateBibleVerse(-1);return true;}
        return false;
    }
    void BibleManager(){state.SettingsCategory="bible";Settings();}
    void BibleSettings(StackPanel form)
    {
        form.Children.Add(Text(T("Библия: переводы и оформление","Біблія: переклади та оформлення")));form.Children.Add(Button(T("Импортировать папку переводов","Імпортувати папку перекладів"),()=>{var dialog=new OpenFolderDialog{Title=T("Папка переводов BibleQuote / VisioBible","Папка перекладів BibleQuote / VisioBible")};if(dialog.ShowDialog(this)==true)DiscoverBibles(dialog.FolderName);}));form.Children.Add(Button(T("Импортировать ZIP / MyBible / Bibleqt.ini","Імпортувати ZIP / MyBible / Bibleqt.ini"),()=>{var dialog=new OpenFileDialog{Filter="Библейские модули|*.zip;*.SQLite3;*.ini"};if(dialog.ShowDialog(this)==true)DiscoverBibles(dialog.FileName);}));
        var phrase=new CheckBox{Content=T("Точная фраза","Точна фраза"),IsChecked=state.BibleExactPhrase,Margin=new Thickness(3)};phrase.Click+=(_,_)=>{state.BibleExactPhrase=phrase.IsChecked==true;if(biblePhrase!=null)biblePhrase.IsChecked=state.BibleExactPhrase;Persist();};form.Children.Add(phrase);
        var parallel=new CheckBox{Content=T("Просмотр двух переводов рядом","Перегляд двох перекладів поруч"),IsChecked=state.BibleParallel,Margin=new Thickness(3)};var two=new CheckBox{Content=T("Показывать два перевода и на проекторе","Показувати два переклади й на проєкторі"),IsChecked=state.BibleOutputParallel,Margin=new Thickness(3)};var translations=bible.Translations();var secondary=new ComboBox{ItemsSource=translations.Where(t=>t.Id!=state.BiblePrimary).ToList(),SelectedItem=translations.FirstOrDefault(t=>t.Id==state.BibleSecondary&&t.Id!=state.BiblePrimary),Margin=new Thickness(3),Tag="BibleSecondaryTranslation"};
        foreach(var element in new UIElement[]{parallel,Text(T("Второй перевод","Другий переклад")),secondary,two})form.Children.Add(element);
        form.Children.Add(Button(T("Оформление Библии и хромакей","Оформлення Біблії та хромакей"),()=>SelectSettingsCategory("projection")));
        form.Children.Add(Button(T("Сохранить настройки Библии","Зберегти налаштування Біблії"),()=>{
            state.BibleParallel=parallel.IsChecked==true;state.BibleOutputParallel=two.IsChecked==true;
            state.BibleSecondary=(secondary.SelectedItem as BibleTranslation)?.Id;
            Persist();Build();RefreshStagedBible();BibleManager();status.Text=T("Настройки Библии сохранены","Налаштування Біблії збережено");
        }));
        foreach(var module in translations){form.Children.Add(Text(module+" · "+module.Books+T(" книг, "," книг, ")+module.Verses+T(" стихов"," віршів")));if(module.Warning!="")form.Children.Add(Text(module.Warning,true));if(module.Copyright!="")form.Children.Add(Text(BibleText.Plain(module.Copyright),true));form.Children.Add(Button(T("Убрать перевод из программы","Прибрати переклад із програми"),()=>{bible.Remove(module.Id);if(state.BiblePrimary==module.Id)state.BiblePrimary=null;if(state.BibleSecondary==module.Id)state.BibleSecondary=null;state.BiblePreviewActive=false;Persist();Build();BibleManager();}));}
    }
    async void DiscoverBibles(string source)
    {
        try{var candidates=await Task.Run(()=>BibleImporter.Discover(source));if(candidates.Count==0){status.Text=T("Библейские модули не найдены","Біблійні модулі не знайдено");return;}var form=Stack(Text(T("Выберите переводы для импорта","Оберіть переклади для імпорту")));var boxes=candidates.Select(c=>new CheckBox{Content=c,IsChecked=candidates.Count==1,Margin=new Thickness(4),Foreground=fg}).ToList();foreach(var box in boxes)form.Children.Add(box);var all=new CheckBox{Content=T("Выбрать все","Вибрати всі"),Margin=new Thickness(4),Foreground=fg};all.Click+=(s,e)=>{foreach(var box in boxes)box.IsChecked=all.IsChecked;};form.Children.Add(all);var progress=Text("");form.Children.Add(progress);var import=Button(T("Импортировать выбранные","Імпортувати вибрані"),()=>{});import.Click+=async(s,e)=>{var selected=boxes.Where(b=>b.IsChecked==true).Select(b=>(BibleImportCandidate)b.Content).ToList();if(selected.Count==0)return;import.IsEnabled=false;bibleImportCancel?.Cancel();var cancellation=bibleImportCancel=new();var failures=new List<string>();string? first=null;foreach(var item in selected){if(cancellation.IsCancellationRequested)break;progress.Text=T("Импорт: ","Імпорт: ")+item.Name;try{var id=await Task.Run(()=>bible.Import(BibleImporter.Read(item,cancellation.Token),cancellation.Token));first??=id;}catch(OperationCanceledException){break;}catch(Exception ex){failures.Add(item.Name+": "+ex.Message);}}if(!IsLoaded||cancellation.IsCancellationRequested)return;if(first!=null){state.BiblePrimary=first;state.BibleSelected=new(){1};Persist();Build();}BibleManager();if(failures.Count>0&&center.Content is StackPanel result)result.Children.Add(Text(string.Join(Environment.NewLine,failures),true));status.Text=failures.Count==0?T("Импорт завершён","Імпорт завершено"):T("Часть модулей не импортирована. Причины показаны в переводах.","Частину модулів не імпортовано. Причини показані в перекладах.");};form.Children.Add(import);form.Children.Add(Button(T("Отмена","Скасувати"),()=>{bibleImportCancel?.Cancel();BibleManager();}));form.Tag="Settings";center.Content=form;workScroll.ScrollToTop();}catch(Exception e){status.Text=e.Message;}
    }
}
