using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace ServiceCenter;

public sealed class QueueFileChoice(bool available,Action changed):INotifyPropertyChanged
{
    public bool Available {get;}=available;
    bool selected;
    public bool IsChecked {get=>selected;set{value&=Available;if(selected==value)return;selected=value;PropertyChanged?.Invoke(this,new(nameof(IsChecked)));changed();}}
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed partial class MainWindow
{
    ComboBox? savedQueuePicker;TextBlock? queueSavedNotice;Button? queueSendButton;
    bool buildingQueue,queueSendMode;
    readonly Dictionary<string,QueueFileChoice> queueSendChoices=new(StringComparer.OrdinalIgnoreCase);
    sealed record QueueOption(Guid? Id,string Name){public override string ToString()=>Name;}
    UIElement QueuePane()
    {
        queueSendButton=null;
        Detach(queueList);var panel=new Grid{Margin=new Thickness(5)};
        panel.RowDefinitions.Add(new(){Height=GridLength.Auto});panel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var heading=new StackPanel();
        savedQueuePicker=new ComboBox{Margin=new Thickness(3),ToolTip=T("Загрузить сохранённый список","Завантажити збережений список")};
        savedQueuePicker.SelectionChanged+=(_,_)=>{if(!buildingQueue&&savedQueuePicker.SelectedItem is QueueOption{Id:Guid id})LoadSongQueue(id);else if(!buildingQueue&&savedQueuePicker.SelectedItem is QueueOption{Id:null}){state.SavedQueueId=null;Persist();UpdateSavedQueuePicker();}};
        heading.Children.Add(savedQueuePicker);
        var actions=new WrapPanel();actions.Children.Add(Button(T("Сохранить","Зберегти"),()=>{if(state.SavedQueueId is Guid id){SongQueues.Update(state,id);Persist();UpdateSavedQueuePicker();}else QueueNameDialog(false);}));
        var choir=Button("Хор",OpenChoir);choir.Tag="Choir";choir.ToolTip=T("Выбрать песню по первым словам","Вибрати пісню за першими словами");actions.Children.Add(choir);
        var more=Button("⋯",()=>{});more.ContextMenu=new ContextMenu();
        void Menu(string label,Action run,Func<bool>? enabled=null){var item=new MenuItem{Header=label};item.Click+=(_,_)=>run();more.ContextMenu.Items.Add(item);more.ContextMenu.Opened+=(_,_)=>item.IsEnabled=enabled?.Invoke()??true;}
        Menu(T("Создать песню…","Створити пісню…"),()=>SongWorkbench());
        Menu(T("Очередь в сценарий","Чергу до сценарію"),()=>AddPlanPaths(state.SongQueue),()=>state.SongQueue.Count>0);
        Menu(T("Преобразовать очередь…","Перетворити чергу…"),()=>SongWorkbench(state.SongQueue.Where(Comparison.SongComparison.Supported).ToArray()),()=>state.SongQueue.Any(Comparison.SongComparison.Supported));
        Menu(T("Новая очередь","Нова черга"),()=>{state.SongQueue.Clear();state.SavedQueueId=null;queueSendChoices.Clear();RefreshQueue();Persist();});
        Menu(T("Сохранить как…","Зберегти як…"),()=>QueueNameDialog(false));
        Menu(T("Переименовать список…","Перейменувати список…"),()=>QueueNameDialog(true),()=>state.SavedQueueId!=null);
        Menu(T("Удалить сохранённый список…","Видалити збережений список…"),DeleteSongQueueDialog,()=>state.SavedQueueId!=null);
        more.Click+=(_,_)=>{more.ContextMenu.PlacementTarget=more;more.ContextMenu.IsOpen=true;};actions.Children.Add(more);heading.Children.Add(actions);
        queueSavedNotice=Text("",true);queueSavedNotice.FontSize=11;heading.Children.Add(queueSavedNotice);panel.Children.Add(heading);
        queueList.DisplayMemberPath="";queueList.ItemTemplate=QueueItemTemplate();queueList.ItemContainerStyle=QueueItemStyle();ScrollViewer.SetHorizontalScrollBarVisibility(queueList,ScrollBarVisibility.Disabled);
        var queueBody=new Grid{ClipToBounds=true};queueBody.Children.Add(queueList);var empty=(FrameworkElement)EmptyState("lucide-layers",T("Очередь пуста","Черга порожня"),T("Найдите песню и добавьте её двойным щелчком.","Знайдіть пісню та додайте її подвійним клацанням."),T("Поиск песен","Пошук пісень"),FocusSongSearch,true);
        var emptyStyle=new Style(typeof(FrameworkElement));emptyStyle.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));var showEmpty=new DataTrigger{Binding=new Binding("HasItems"){Source=queueList},Value=false};showEmpty.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible));emptyStyle.Triggers.Add(showEmpty);var emptyScroll=new ScrollViewer{Content=empty,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Style=emptyStyle,AllowDrop=true};emptyScroll.Drop+=(_,e)=>DropQueue(e);queueBody.Children.Add(emptyScroll);Grid.SetRow(queueBody,1);panel.Children.Add(queueBody);
        var footer=new StackPanel();var controls=new WrapPanel();controls.Children.Add(Button("↑",()=>MoveQueue(-1)));controls.Children.Add(Button("↓",()=>MoveQueue(1)));
        var compare=Button(T("Сравнить…","Порівняти…"),OpenComparison);
        compare.Tag="CompareComputers";compare.ToolTip=T("Сравнить песни на двух компьютерах","Порівняти пісні на двох комп’ютерах");controls.Children.Add(compare);
        controls.Children.Add(Button(T("Убрать","Прибрати"),()=>{var indices=queueList.SelectedItems.Cast<Song>().Select(s=>queueList.Items.IndexOf(s)).OrderDescending().ToList();foreach(int i in indices)if(i>=0)state.SongQueue.RemoveAt(i);RefreshQueue();AddHistory(T("Песни убраны из очереди","Пісні прибрано з черги"));Persist();}));footer.Children.Add(controls);
        if(!queueSendMode)footer.Children.Add(Button(T("Выбрать для Telegram…","Обрати для Telegram…"),()=>{queueSendMode=true;queueSendChoices.Clear();RefreshQueue();RefreshQueuePane();}));
        else
        {
            var selection=new WrapPanel();selection.Children.Add(Button(T("Все","Усі"),()=>{foreach(var choice in queueSendChoices.Values)choice.IsChecked=true;}));selection.Children.Add(Button(T("Отмена","Скасувати"),()=>{queueSendMode=false;queueSendChoices.Clear();RefreshQueuePane();}));footer.Children.Add(selection);
            queueSendButton=Button("",async()=>await UnigramSendOriginals(QueueOriginalPaths()));queueSendButton.ToolTip=T("Выбрать получателя в Telegram","Обрати одержувача в Telegram");footer.Children.Add(queueSendButton);
        }
        Grid.SetRow(footer,2);panel.Children.Add(footer);RefreshLibrary();return panel;
    }
    void RefreshQueuePane(){panelBodies["queue"].Content=LibraryPane();}
    void UpdateSavedQueuePicker()
    {
        if(savedQueuePicker==null)return;buildingQueue=true;
        try{savedQueuePicker.ItemsSource=new[]{new QueueOption(null,T("Текущая очередь","Поточна черга"))}.Concat(state.SavedQueues.Select(q=>new QueueOption(q.Id,q.Name))).ToArray();savedQueuePicker.SelectedItem=savedQueuePicker.Items.Cast<QueueOption>().FirstOrDefault(q=>q.Id==state.SavedQueueId)??savedQueuePicker.Items[0];}
        finally{buildingQueue=false;}
        queueSavedNotice!.Text=SongQueues.Changed(state)?T("Есть изменения · сохраните список","Є зміни · збережіть список"):"";
        queueSavedNotice.Visibility=queueSavedNotice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    void UpdateQueueSendCount()
    {
        if(queueSendButton==null)return;int count=QueueOriginalPaths().Length;
        queueSendButton.Content=T("Отправить · ","Надіслати · ")+count;queueSendButton.IsEnabled=count>0;
    }
    string[] QueueOriginalPaths()=>state.SongQueue.Distinct(StringComparer.OrdinalIgnoreCase).Where(path=>queueSendChoices.TryGetValue(path,out var choice)&&choice.IsChecked&&File.Exists(path)&&LibraryService.Supported(path)).ToArray();
    void LoadSongQueue(Guid id)
    {
        SongQueues.Load(state,id);StopMusic();if(state.OpenSong!=null&&state.SongQueue.Contains(state.OpenSong,StringComparer.OrdinalIgnoreCase))OfferSongTrack(state.OpenSong);
        queueSendChoices.Clear();RefreshQueue();Persist();status.Text=T("Очередь загружена","Чергу завантажено");
    }
    void QueueNameDialog(bool rename)
    {
        Guid? id=state.SavedQueueId;var current=state.SavedQueues.FirstOrDefault(q=>q.Id==id);if(rename&&current==null)return;
        var form=new StackPanel{Margin=new Thickness(16)};form.Children.Add(Text(rename?T("Название списка","Назва списку"):T("Сохранить очередь как список","Зберегти чергу як список")));
        var name=new TextBox{Text=rename?current!.Name:"",MaxLength=100,Margin=new Thickness(3)};form.Children.Add(name);var error=Text("",true);form.Children.Add(error);
        Window? dialog=null;var buttons=new WrapPanel();buttons.Children.Add(Button(T("Сохранить","Зберегти"),()=>{try{if(rename)SongQueues.Rename(state,id!.Value,name.Text);else SongQueues.SaveAs(state,name.Text);Persist();UpdateSavedQueuePicker();dialog?.Close();}catch(ArgumentException ex){error.Text=ex.Message;}}));buttons.Children.Add(Button(T("Отмена","Скасувати"),()=>dialog?.Close()));form.Children.Add(buttons);
        dialog=TelegramDialog(rename?T("Переименовать список","Перейменувати список"):T("Сохранить очередь","Зберегти чергу"),form,460,280);dialog.Loaded+=(_,_)=>{name.Focus();name.SelectAll();};dialog.ShowDialog();
    }
    void DeleteSongQueueDialog()
    {
        var queue=state.SavedQueues.FirstOrDefault(q=>q.Id==state.SavedQueueId);if(queue==null)return;
        AppDialogs.Confirm(this,T("Удалить сохранённый список","Видалити збережений список"),"«"+queue.Name+"». "+T("Текущая очередь и файлы останутся доступны.","Поточна черга та файли залишаться доступними."),()=>{SongQueues.Delete(state,queue.Id);Persist();UpdateSavedQueuePicker();},state.Language=="uk");
    }
    DataTemplate QueueItemTemplate()
    {
        var root=new FrameworkElementFactory(typeof(DockPanel));var check=new FrameworkElementFactory(typeof(CheckBox));check.SetValue(DockPanel.DockProperty,Dock.Left);check.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);check.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,5,0));check.SetValue(UIElement.VisibilityProperty,queueSendMode?Visibility.Visible:Visibility.Collapsed);
        check.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding(nameof(Song.Title)){StringFormat=T("Отметить {0}","Позначити {0}")});
        check.SetBinding(ToggleButton.IsCheckedProperty,new Binding("SendChoice.IsChecked"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});check.SetBinding(UIElement.IsEnabledProperty,new Binding("SendChoice.Available"));root.AppendChild(check);
        var marker=new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        marker.SetResourceReference(FrameworkElement.StyleProperty,"PreparationMarker");
        root.AppendChild(marker);
        var stack=new FrameworkElementFactory(typeof(StackPanel));var title=new FrameworkElementFactory(typeof(TextBlock));title.SetBinding(TextBlock.TextProperty,new Binding(nameof(Song.Display)));title.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);title.SetValue(FrameworkElement.MaxHeightProperty,64d);stack.AppendChild(title);
        var note=new FrameworkElementFactory(typeof(TextBlock),"QueueNote");note.SetBinding(TextBlock.TextProperty,new Binding(nameof(Song.QueueNote)));note.SetValue(TextBlock.ForegroundProperty,muted);note.SetValue(TextBlock.FontSizeProperty,11d);note.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);note.SetValue(UIElement.VisibilityProperty,Visibility.Collapsed);stack.AppendChild(note);root.AppendChild(stack);
        var template=new DataTemplate{VisualTree=root};var active=new DataTrigger{Binding=new Binding(nameof(Song.Active)),Value=true};active.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible,"QueueNote"));template.Triggers.Add(active);return template;
    }
    Style QueueItemStyle()
    {
        var style=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8)));style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        var active=new DataTrigger{Binding=new Binding(nameof(Song.Active)),Value=true};active.Setters.Add(new Setter(Control.BackgroundProperty,new SolidColorBrush(Color.FromRgb(22,55,60))));active.Setters.Add(new Setter(Control.BorderBrushProperty,accent));active.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(1)));style.Triggers.Add(active);return style;
    }
}
