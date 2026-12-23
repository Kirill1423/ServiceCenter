using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    LibraryService library=null!;
    readonly ListBox libraryList=new(),queueList=new(),materialList=new(),searchResults=new();
    readonly TextBox songSearch=new(){Margin=new Thickness(4)};
    readonly Popup searchPopup=new(){Placement=PlacementMode.Bottom,StaysOpen=true,AllowsTransparency=true};
    readonly DispatcherTimer searchIdle=new(){Interval=TimeSpan.FromSeconds(10)},searchDelay=new(){Interval=TimeSpan.FromMilliseconds(220)};
    CancellationTokenSource? searchCancellation;bool libraryUiReady;Guid? selectedCategory;
    Point dragStart;string? dragPath;int dragQueueIndex=-1;string searchText="";
    bool searchPending;UIElement? searchSkeleton,searchEmpty;
    void InitLibrary()
    {
        library=new LibraryService(store.DirectoryPath);
        library.Changed+=message=>Dispatcher.BeginInvoke(()=>{if(!IsLoaded)return;status.Text=message;RefreshLibrary();});
        library.SetRoots(state.Roots);
        Closed+=(s,e)=>{searchCancellation?.Cancel();searchIdle.Stop();searchDelay.Stop();library.Dispose();};
    }
    void WireLibraryUi()
    {
        if(libraryUiReady)return;libraryUiReady=true;
        foreach(var list in new[]{libraryList,queueList,materialList,searchResults}){VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(list,true);list.DisplayMemberPath="Display";list.SelectionMode=SelectionMode.Extended;list.Margin=new Thickness(4);}
        materialList.DisplayMemberPath="";materialList.ItemTemplate=(DataTemplate)FindResource("MaterialRow");
        ScrollViewer.SetHorizontalScrollBarVisibility(materialList,ScrollBarVisibility.Disabled);
        foreach(var list in new[]{searchResults,queueList})list.MouseDoubleClick+=(s,e)=>{if(e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject source||ItemsControl.ContainerFromElement(list,source) is not ListBoxItem)return;DoubleClickSong(list);e.Handled=true;};
        songSearch.SizeChanged+=(s,e)=>searchPopup.Width=Math.Max(200,songSearch.ActualWidth);
        songSearch.TextChanged+=(s,e)=>{searchText=songSearch.Text;searchDelay.Stop();searchDelay.Start();TouchSearch();};songSearch.GotKeyboardFocus+=(s,e)=>{if(DateTime.UtcNow>=suppressSearchFocus&&songSearch.Text.Length>0)RunSearch();};songSearch.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){CloseSearch();e.Handled=true;}else TouchSearch();};
        searchIdle.Tick+=(s,e)=>{searchIdle.Stop();CloseSearch();};searchDelay.Tick+=(s,e)=>{searchDelay.Stop();RunSearch();};
        searchResults.MouseMove+=(s,e)=>TouchSearch();searchResults.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)CloseSearch();else TouchSearch();};
        searchResults.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>TouchSearch()));
        WireMaterials();
        foreach(var list in new[]{libraryList,searchResults,queueList})
        {
            list.PreviewMouseLeftButtonDown+=(s,e)=>{dragStart=e.GetPosition(this);dragPath=(list.SelectedItem as Song)?.Path;dragQueueIndex=list==queueList?list.SelectedIndex:-1;};
            list.MouseMove+=(s,e)=>{if(e.LeftButton!=MouseButtonState.Pressed||list.SelectedItem is not Song song)return;var p=e.GetPosition(this);if(Math.Abs(p.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(p.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                var data=new DataObject("ServiceCenterSong",song.Path);if(list==queueList)data.SetData("ServiceCenterQueueIndex",list.SelectedIndex);DragDrop.DoDragDrop(list,data,DragDropEffects.Copy|DragDropEffects.Move);};
            var menu=new ContextMenu();var open=new MenuItem{Header=T("Открыть в докладчике","Відкрити в доповідачі")};open.Click+=(s,e)=>OpenSelected(list);menu.Items.Add(open);AddPresentationCommands(list,menu);var details=new MenuItem{Header=T("Текст и свойства песни","Текст і властивості пісні")};details.Click+=(s,e)=>{if(list.SelectedItem is Song song)ShowSong(song.Path);};menu.Items.Add(details);var add=new MenuItem{Header=T("В очередь","До черги")};add.Click+=(s,e)=>QueueAdd(list);menu.Items.Add(add);var send=new MenuItem{Header=T("Отправить исходные файлы в Telegram…","Надіслати вихідні файли в Telegram…")};send.Click+=(s,e)=>TelegramSendOriginals(list);menu.Items.Add(send);var remove=new MenuItem{Header=T("В корзину библиотеки","До кошика бібліотеки")};remove.Click+=(s,e)=>{foreach(var song in list.SelectedItems.OfType<Song>().ToList())library.Delete(song.Path);AddHistory(T("Материалы в корзине","Матеріали у кошику"));RefreshLibrary();};menu.Items.Add(remove);list.ContextMenu=menu;
        }
        queueList.AllowDrop=true;queueList.Drop+=(s,e)=>DropQueue(e);
    }
    void DropQueue(DragEventArgs e)
    {
        if(e.Data.GetData("ServiceCenterSong") is not string path)return;int target=queueList.Items.Count;
        var item=ItemsControl.ContainerFromElement(queueList,e.OriginalSource as DependencyObject) as ListBoxItem;if(item!=null)target=queueList.ItemContainerGenerator.IndexFromContainer(item);
        if(e.Data.GetDataPresent("ServiceCenterQueueIndex")){int source=(int)e.Data.GetData("ServiceCenterQueueIndex");ReorderQueue(source,target);}else state.SongQueue.Insert(Math.Clamp(target,0,state.SongQueue.Count),path);
        AddHistory(T("Очередь изменена","Чергу змінено"));RefreshQueue();Persist();e.Handled=true;
    }
    DateTime suppressSearchFocus;
    void CloseSearch(){suppressSearchFocus=DateTime.UtcNow.AddMilliseconds(500);searchDelay.Stop();searchCancellation?.Cancel();searchPending=false;searchPopup.IsOpen=false;UpdateSearchVisuals();}
    const double SearchRowHeight=38;
    void UpdateSearchVisuals()
    {
        bool empty=searchResults.Items.Count==0;
        if(searchSkeleton!=null)searchSkeleton.Visibility=searchPending?Visibility.Visible:Visibility.Collapsed;
        if(searchEmpty!=null)searchEmpty.Visibility=!searchPending&&empty?Visibility.Visible:Visibility.Collapsed;
        searchResults.Visibility=searchPending||empty?Visibility.Hidden:Visibility.Visible;
        searchResults.Height=SearchRowHeight*(searchPending||empty?3:Math.Min(3,searchResults.Items.Count));
    }
    void TouchSearch(){searchIdle.Stop();searchIdle.Start();}
    async void RunSearch()
    {
        searchDelay.Stop();
        searchCancellation?.Cancel();var cancellation=searchCancellation=new();string query=songSearch.Text;
        if(string.IsNullOrWhiteSpace(query)){CloseSearch();return;}
        searchPending=true;UpdateSearchVisuals();searchPopup.IsOpen=true;TouchSearch();
        try{remoteSearchSongs.Clear();await SearchEverywhere(query,cancellation.Token);}
        catch(OperationCanceledException){}catch(Exception e){ReportError(T("Не удалось найти песни","Не вдалося знайти пісні"),e);}
        finally{if(ReferenceEquals(searchCancellation,cancellation)){searchPending=false;UpdateSearchVisuals();}}
    }
    UIElement SearchPane()
    {
        WireLibraryUi();Detach(songSearch);Detach(searchResults);Detach(noticeHost);CloseSearch();
        songSearch.Text=searchText;songSearch.ToolTip=T("Название, слова или точная фраза в кавычках","Назва, слова або точна фраза в лапках");
        searchResults.DisplayMemberPath="";searchResults.ItemTemplate=(DataTemplate)FindResource("SongSearchRow");
        searchResults.Margin=searchResults.Padding=searchResults.BorderThickness=new Thickness(0);
        ScrollViewer.SetHorizontalScrollBarVisibility(searchResults,ScrollBarVisibility.Disabled);
        var style=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));
        style.Setters.Add(new Setter(FrameworkElement.HeightProperty,SearchRowHeight));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Stretch));
        searchResults.ItemContainerStyle=style;
        var resultView=new Grid{MaxHeight=SearchRowHeight*3,ClipToBounds=true};resultView.Children.Add(searchResults);searchSkeleton=Skeleton();resultView.Children.Add(searchSkeleton);searchEmpty=EmptyState("fluent-search",T("Совпадений нет","Збігів немає"),T("Попробуйте другое название или слова песни.","Спробуйте іншу назву або слова пісні."),compact:true);resultView.Children.Add(searchEmpty);UpdateSearchVisuals();
        searchPopup.PlacementTarget=songSearch;searchPopup.Child=new Border{Background=surface,BorderBrush=accent,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Child=resultView};

        return Stack(Text(T("Поиск песен — Telegram и папки","Пошук пісень — Telegram і папки")),songSearch,noticeHost);
    }
    UIElement LibraryPane()=>state.PlanMode?PlanPane():QueuePane();
    void ConnectFolder(){var dialog=new OpenFolderDialog{Title=T("Выберите существующую папку презентаций","Оберіть наявну папку презентацій"),Multiselect=true};if(dialog.ShowDialog(this)!=true)return;foreach(string path in dialog.FolderNames)if(!state.Roots.Contains(path,StringComparer.OrdinalIgnoreCase))state.Roots.Add(path);library.SetRoots(state.Roots);AddHistory(T("Подключены папки","Підключено папки"));Persist();status.Text=T("Началась фоновая индексация","Почалася фонова індексація");}
    void FolderSettings(StackPanel form){MaterialLocationSettings(form);form.Children.Add(Text(T("Папки презентаций","Папки презентацій")));form.Children.Add(Button(T("Подключить папку","Підключити папку"),()=>{ConnectFolder();Settings();}));foreach(var path in state.Roots.ToList()){form.Children.Add(Text(path,true));form.Children.Add(Button(T("Отключить папку","Відключити папку"),()=>{state.Roots.Remove(path);library.SetRoots(state.Roots);Persist();RefreshLibrary();Settings();}));}form.Children.Add(Button(T("Проверить изменения","Перевірити зміни"),()=>_ = library.ScanAsync()));form.Children.Add(Button(T("Обслуживание библиотеки…","Обслуговування бібліотеки…"),()=>SelectSettingsCategory("maintenance")));}
    void RefreshLibrary(){if(library==null)return;string? selected=(libraryList.SelectedItem as Song)?.Path;libraryList.ItemsSource=library.List();if(selected!=null)libraryList.SelectedItem=libraryList.Items.Cast<Song>().FirstOrDefault(s=>s.Path==selected);RefreshMaterials();RefreshQueue();}
    void RefreshQueue()
    {
        if(library==null)return;
        var before=QueuePositions();
        if(before.Length>state.SongQueue.Count)
        {
            int removed=0;
            while(removed<state.SongQueue.Count&&before[removed]==state.SongQueue[removed])removed++;
            LeaveView("removedSong",queueList.ItemContainerGenerator.ContainerFromIndex(removed) as ListBoxItem);
        }
        else if(before.Length<state.SongQueue.Count)LeaveView("removedSong",null);
        var selected=queueList.SelectedItems.OfType<Song>().Select(s=>((int)s.Score,s.Path)).ToList();
        var currentPaths=state.SongQueue.ToHashSet(StringComparer.OrdinalIgnoreCase);foreach(var oldPath in queueSendChoices.Keys.Where(path=>!currentPaths.Contains(path)).ToArray())queueSendChoices.Remove(oldPath);
        int active=state.BiblePreviewActive?-1:state.SongQueue.FindIndex(path=>string.Equals(path,state.OpenSong,StringComparison.OrdinalIgnoreCase));
        queueList.ItemsSource=state.SongQueue.Select((path,index)=>
        {
            bool available=File.Exists(path)&&LibraryService.Supported(path);if(!queueSendChoices.TryGetValue(path,out var choice)||choice.Available!=available)queueSendChoices[path]=choice=new QueueFileChoice(available,UpdateQueueSendCount);
            string note=index==active?T("В докладчике","У доповідачі"):"";
            if(index==active&&state.SongTracks.TryGetValue(path,out var track))note+=" · "+VideoFiles.Title(track);
            return WithBadge((library.Get(path,false)??new Song(path,Path.GetFileNameWithoutExtension(path),"","",!File.Exists(path),false)) with{Score=index,Active=index==active,QueueNote=note,SendChoice=choice});
        }).ToList();
        foreach(var (index,path) in selected)
        {
            var match=index<queueList.Items.Count&&queueList.Items[index] is Song song&&song.Path.Equals(path,StringComparison.OrdinalIgnoreCase)?song:queueList.Items.OfType<Song>().FirstOrDefault(s=>s.Path.Equals(path,StringComparison.OrdinalIgnoreCase)&&!queueList.SelectedItems.Contains(s));
            if(match!=null)queueList.SelectedItems.Add(match);
        }
        UpdateSavedQueuePicker();UpdateQueueSendCount();UpdatePreparation();AnimateQueue(before);
    }
    async void QueueAdd(ListBox from)
    {
        if(from==materialList){QueueMaterials();return;}
        var selected=from.SelectedItems.OfType<Song>().Select(s=>(s.Path,Remote:remoteSearchSongs.GetValueOrDefault(s.Path))).ToArray();
        int added=0;
        try
        {
            foreach(var song in selected)
            {
                if(song.Remote!=null)
                {
                    var session=telegram;if(session==null)continue;
                    var token=telegramLifetime.Token;
                    var path=await session.ImportPresentation(song.Remote,token);
                    if(await QueueTelegramFile(path,false,token))added++;
                }
                else if(!song.Path.StartsWith("tg:",StringComparison.Ordinal))
                {
                    state.SongQueue.Add(song.Path);added++;
                }
            }
            RefreshQueue();
            if(added>0){AddHistory(T("Песни добавлены в очередь","Пісні додано до черги"));Persist();}
        }
        catch(OperationCanceledException){}
        catch(Exception error){RefreshQueue();Persist();ReportError(T("Не удалось добавить песню","Не вдалося додати пісню"),error);}
    }
    void MoveQueue(int delta){int source=queueList.SelectedIndex,target=source+delta;if(source<0||target<0||target>=state.SongQueue.Count)return;(state.SongQueue[source],state.SongQueue[target])=(state.SongQueue[target],state.SongQueue[source]);RefreshQueue();queueList.SelectedIndex=target;AddHistory(T("Порядок очереди изменён","Порядок черги змінено"));Persist();}
    void ReorderQueue(int source,int target){if(source<0||source>=state.SongQueue.Count)return;var path=state.SongQueue[source];state.SongQueue.RemoveAt(source);if(source<target)target--;state.SongQueue.Insert(Math.Clamp(target,0,state.SongQueue.Count),path);}
    async void OpenSelected(ListBox list){if(list==materialList){PreviewMaterial();return;}if(list.SelectedItem is Song song)try{var path=await ResolveSong(song.Path);if(path!=null)OpenPresenter(path);}catch(Exception error){ReportError(T("Не удалось открыть песню","Не вдалося відкрити пісню"),error);}}
    void DoubleClickSong(ListBox list){if(list==queueList&&queueSendMode)return;if(list==queueList)OpenSelected(list);else {QueueAdd(list);CloseSearch();}}
    ListBox ActiveList()=>searchResults.IsKeyboardFocusWithin?searchResults:materialList.IsKeyboardFocusWithin?materialList:queueList;
    void ShowSong(string path)
    {
        if(!File.Exists(path)){status.Text=T("Файл не найден: ","Файл не знайдено: ")+path;return;}var song=library.Get(path);if(song==null)return;AddHistory(T("Свойства песни: ","Властивості пісні: ")+song.Title);Persist();
        var text=new TextBox{Text=song.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MinHeight=120,MaxHeight=320,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var view=Stack(Text(song.Title),Text(T("Текст материала","Текст матеріалу")),text,Text(song.Warning,true),Button(T("В очередь","До черги"),()=>{state.SongQueue.Add(path);RefreshQueue();Persist();}),Button(T("Открыть исходный файл","Відкрити вихідний файл"),()=>{try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch(Exception e){status.Text=e.Message;}}));
        var categories=Options(VisibleFolders().Select(c=>MaterialCatalog.Breadcrumb(state,c)).ToArray(),0);view.Children.Add(Text(T("Добавить в категорию","Додати до категорії")));view.Children.Add(categories);view.Children.Add(Button(T("Добавить","Додати"),()=>{var all=VisibleFolders().ToList();if(categories.SelectedIndex<0)return;AssignSong(path,all[categories.SelectedIndex].Id);RefreshLibrary();status.Text=T("Добавлено в категорию","Додано до категорії");}));center.Content=view;
    }
    void AddLibraryTrash(StackPanel stack)
    {
        stack.Children.Add(Text(T("Материалы библиотеки","Матеріали бібліотеки")));foreach(var song in library.List(deleted:true)){var row=new WrapPanel();row.Children.Add(Text(song.Title+"   ·   "+System.IO.Path.GetDirectoryName(song.Path)));row.Children.Add(Button(T("Восстановить","Відновити"),()=>{library.Delete(song.Path,restore:true);auditReport=null;RefreshLibrary();Trash();}));row.Children.Add(Button(T("Удалить запись навсегда","Видалити запис назавжди"),()=>{library.Delete(song.Path,permanent:true);RefreshLibrary();Trash();}));stack.Children.Add(row);}
    }
}
