// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly string[] MaterialGlyphs=["\uE8A1","\uE8D6","\uE714","\uEB9F","\uEA90","\uE768","\uE736","\uE70B","\uE789"];
    string[] MaterialKinds=>state.Language=="uk"
        ?["Презентації","Музика","Відео","Зображення","PDF","YouTube","Писання","Нотатки","Оголошення"]
        :["Презентации","Музыка","Видео","Изображения","PDF","YouTube","Писание","Заметки","Объявления"];
    TextBox materialQuery=null!;
    ComboBox materialFilter=null!;
    TextBlock materialCount=null!,materialsEmpty=null!;
    Grid? materialBlank;
    Button? materialReset,materialFolderSetup;
    bool pinnedOnly;
    readonly List<MaterialRow> materialRows=[];
    List<string> CurrentOrder=>CurrentFolder?.MaterialOrder??state.MaterialOrder;
    Category? CurrentFolder=>state.Categories.Find(c=>c.Id==selectedCategory);
    Button Compact(string label,string hint,Action action)
    {
        var button=Button(label,action);
        button.ToolTip=hint;button.Padding=new Thickness(8,2,8,2);button.Margin=new Thickness(2,1,2,1);
        System.Windows.Automation.AutomationProperties.SetName(button,hint);
        return button;
    }
    static MenuItem MaterialChoice(ItemsControl menu,string label,Action act)
    {
        var item=new MenuItem{Header=label};item.Click+=(_,_)=>act();menu.Items.Add(item);return item;
    }
    static void PopupMenu(Button button,ContextMenu menu)
    {
        menu.PlacementTarget=button;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }
    void AddMaterialsMenu(Button anchor)
    {
        var menu=new ContextMenu();
        MaterialChoice(menu,T("Песня из текста…","Пісня з тексту…"),()=>SongWorkbench());
        MaterialChoice(menu,T("Преобразовать песни…","Перетворити пісні…"),()=>SongWorkbench([]));
        MaterialChoice(menu,T("Файлы с компьютера…","Файли з комп’ютера…"),PickMaterials);
        MaterialChoice(menu,T("Ссылка YouTube…","Посилання YouTube…"),()=>MaterialEditor(MaterialKind.YouTube));
        MaterialChoice(menu,T("Выбранные стихи Библии","Вибрані вірші Біблії"),SaveScripture);
        MaterialChoice(menu,T("Текстовая заметка…","Текстова нотатка…"),()=>MaterialEditor(MaterialKind.Note));
        MaterialChoice(menu,T("Объявление…","Оголошення…"),()=>MaterialEditor(MaterialKind.Announcement));
        menu.Items.Add(new Separator());
        MaterialChoice(menu,T("Новая категория…","Нова категорія…"),NewCategory);
        if(CurrentFolder is {} folder)
        {
            MaterialChoice(menu,T("Вложенная папка…","Вкладена папка…"),()=>FolderEditor(null,folder.Id));
            MaterialChoice(menu,T("Изменить папку…","Змінити папку…"),()=>FolderEditor(folder,folder.Parent));
        }
        MaterialChoice(menu,T("Папка хранения…","Папка зберігання…"),OpenFolderSettings);
        PopupMenu(anchor,menu);
    }
    UIElement MaterialsPane()
    {
        Detach(folders);Detach(materialList);
        var panel=new Grid{ClipToBounds=true,AllowDrop=true};
        panel.RowDefinitions.Add(new(){Height=GridLength.Auto});
        panel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        var bar=new DockPanel{Margin=new Thickness(1,1,1,4)};
        panel.Children.Add(bar);
        var label=new TextBlock{Text=PanelName("materials"),FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,
            FontSize=13,Margin=new Thickness(6,0,7,0)};
        bar.Children.Add(label);
        var hide=Compact("−",T("Скрыть материалы","Приховати матеріали"),()=>ToggleWorkspacePanel("materials"));
        hide.Tag="PanelToggle:materials";hide.Width=24;hide.Height=24;hide.Padding=new Thickness(0);hide.VerticalAlignment=VerticalAlignment.Top;
        DockPanel.SetDock(hide,Dock.Right);bar.Children.Add(hide);
        Button add=null!;
        add=Compact(T("＋ Добавить","＋ Додати"),T("Добавить материал или папку","Додати матеріал або папку"),()=>AddMaterialsMenu(add));
        add.Style=(Style)FindResource("AccentButton");add.Tag="AddMaterial";bar.Children.Add(add);
        materialCount=Text("",true);materialCount.VerticalAlignment=VerticalAlignment.Center;materialCount.Margin=new Thickness(6,0,7,0);materialCount.FontSize=12;
        DockPanel.SetDock(materialCount,Dock.Right);bar.Children.Add(materialCount);
        var preview=Compact(T("Предпросмотр","Перегляд"),T("Открыть выбранное","Відкрити вибране"),PreviewMaterial);
        preview.Tag="PreviewMaterial";DockPanel.SetDock(preview,Dock.Right);bar.Children.Add(preview);
        var filter=materialFilter=new ComboBox{ItemsSource=new[]{T("Все типы","Усі типи")}.Concat(MaterialKinds).ToArray(),
            SelectedIndex=materialFilter?.SelectedIndex??0,Margin=new Thickness(4,1,4,1),Width=146,Tag="MaterialType"};
        DockPanel.SetDock(filter,Dock.Right);bar.Children.Add(filter);
        var search=new Grid{Margin=new Thickness(4,0,0,0)};
        var input=materialQuery=new TextBox{Text=materialQuery?.Text??"",Margin=new Thickness(0,1,0,1),Tag="SearchMaterials",
            VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(10,3,34,3)};
        var hint=Text(T("Поиск в материалах","Пошук у матеріалах"),true);
        hint.Margin=new Thickness(11,0,0,0);hint.VerticalAlignment=VerticalAlignment.Center;hint.IsHitTestVisible=false;
        hint.TextWrapping=TextWrapping.NoWrap;hint.TextTrimming=TextTrimming.CharacterEllipsis;
        var clear=Compact("×",T("Очистить поиск","Очистити пошук"),()=>input.Clear());
        clear.HorizontalAlignment=HorizontalAlignment.Right;clear.Background=Brushes.Transparent;clear.BorderThickness=new Thickness(0);
        void QueryChanged(){hint.Visibility=input.Text==""?Visibility.Visible:Visibility.Collapsed;clear.Visibility=input.Text==""?Visibility.Collapsed:Visibility.Visible;}
        input.TextChanged+=(_,_)=>{QueryChanged();FilterMaterials();};QueryChanged();
        input.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){input.Clear();e.Handled=true;}else if(e.Key==Key.Enter&&materialList.Items.Count>0){if(materialList.SelectedIndex<0)materialList.SelectedIndex=0;PreviewMaterial();e.Handled=true;}};
        filter.SelectionChanged+=(_,_)=>FilterMaterials();
        search.Children.Add(input);search.Children.Add(hint);search.Children.Add(clear);bar.Children.Add(search);
        var body=new Grid();Grid.SetRow(body,1);panel.Children.Add(body);
        body.ColumnDefinitions.Add(new(){Width=GridLength.Auto});body.ColumnDefinitions.Add(new());
        folders.Width=186;folders.Margin=new Thickness(0);
        var tree=new ScrollViewer{Content=folders,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        body.Children.Add(tree);
        var rowStyle=new Style(typeof(ListBoxItem),(Style)FindResource(typeof(ListBoxItem)));
        rowStyle.Setters.Add(new Setter(PaddingProperty,new Thickness(6,1,6,1)));
        rowStyle.Setters.Add(new Setter(MarginProperty,new Thickness(0)));
        materialList.ItemContainerStyle=rowStyle;
        materialList.Padding=new Thickness(2);
        materialList.Margin=new Thickness(4,0,0,0);materialList.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        materialList.ItemTemplate=(DataTemplate)FindResource("MaterialRow");Grid.SetColumn(materialList,1);body.Children.Add(materialList);
        materialBlank=new Grid{Margin=new Thickness(5,0,0,0),Background=surface,ClipToBounds=true};
        Grid.SetColumn(materialBlank,1);body.Children.Add(materialBlank);
        var row=new DockPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0)};
        materialFolderSetup=Compact(T("Настройки папок","Налаштування папок"),T("Подключить папку","Підключити папку"),OpenFolderSettings);
        materialReset=Compact(T("Сбросить","Скинути"),T("Сбросить фильтры","Скинути фільтри"),()=>SelectFolder(null));
        foreach(var action in new[]{materialFolderSetup,materialReset}){DockPanel.SetDock(action,Dock.Right);row.Children.Add(action);}
        materialsEmpty=Text("",true);materialsEmpty.VerticalAlignment=VerticalAlignment.Center;materialsEmpty.Margin=new Thickness(6,0,0,0);
        row.Children.Add(materialsEmpty);materialBlank.Children.Add(row);
        panel.SizeChanged+=(_,_)=>{
            double width=panel.ActualWidth;
            label.Visibility=width<755?Visibility.Collapsed:Visibility.Visible;
            folders.Width=width<660?134:186;
            foreach(var child in folders.Children.OfType<StackPanel>())child.Width=folders.Width;
            preview.Visibility=width<650?Visibility.Collapsed:Visibility.Visible;
            materialCount.Visibility=width<550?Visibility.Collapsed:Visibility.Visible;
            filter.Width=width<510?102:146;
        };
        panel.DragOver+=(_,e)=>MaterialDragOver(e);
        panel.Drop+=(_,e)=>MaterialDrop(e,selectedCategory);
        RefreshFolders();RefreshLibrary();return panel;
    }

    void RefreshMaterials()
    {
        if(materialBlank==null)return;
        var saved=state.Materials.Where(m=>m.Kind is MaterialKind.Presentation or MaterialKind.Pdf)
            .GroupBy(m=>m.Source,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
        var included=new HashSet<Guid>();
        var labels=MaterialKinds;
        materialRows.Clear();
        var legacy=selectedCategory is Guid id?library.List(id).Select(s=>s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase):null;
        void Add(MaterialItem item,bool inLibrary,bool missing)
        {
            if(!Enum.IsDefined(item.Kind)||pinnedOnly&&!item.Pinned)return;
            if(selectedCategory is Guid folder&&!item.Folders.Contains(folder)&&legacy?.Contains(item.Source)!=true)return;
            bool deck=item.Kind is MaterialKind.Presentation or MaterialKind.Pdf;
            var badge=deck&&!missing?Badge(item.Source):null;
            string type=item.Kind<MaterialKind.YouTube?Path.GetExtension(item.Source).TrimStart('.').ToUpperInvariant():labels[(int)item.Kind];
            string detail=missing?T("Файл недоступен","Файл недоступний"):item.Copied?T("Локальная копия","Локальна копія"):
                item.Kind<MaterialKind.YouTube?T("Оригинал","Оригінал"):item.Kind==MaterialKind.Note?T("Только оператору","Лише оператору"):"";
            materialRows.Add(new(item,type,MaterialGlyphs[(int)item.Kind],detail,missing,inLibrary,badge));
        }
        foreach(var song in libraryList.Items.OfType<Song>())
        {
            if(saved.TryGetValue(song.Path,out var item))included.Add(item.Id);
            else item=new(){Title=song.Title,Source=song.Path,Kind=song.Path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)?MaterialKind.Pdf:MaterialKind.Presentation};
            Add(item,true,song.Missing);
        }
        foreach(var item in state.Materials)
            if(!included.Contains(item.Id))Add(item,false,item.Kind<MaterialKind.YouTube&&!File.Exists(item.Source));
        var rank=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var key in CurrentOrder)rank.TryAdd(key,rank.Count);
        materialRows.Sort((a,b)=>{
            int compare=b.Pinned.CompareTo(a.Pinned);
            if(compare==0)compare=rank.GetValueOrDefault(a.Item.Key,int.MaxValue).CompareTo(rank.GetValueOrDefault(b.Item.Key,int.MaxValue));
            if(compare==0)compare=a.InLibrary.CompareTo(b.InLibrary);
            if(compare==0)compare=StringComparer.CurrentCultureIgnoreCase.Compare(a.Display,b.Display);
            return compare!=0?compare:StringComparer.Ordinal.Compare(a.Item.Key,b.Item.Key);
        });
        FilterMaterials();
    }
    void FilterMaterials(string? focus=null)
    {
        if(materialBlank==null)return;
        var selected=focus??(materialList.SelectedItem as MaterialRow)?.Item.Key;
        int filter=materialFilter.SelectedIndex-1;
        string query=materialQuery.Text.Trim();
        var items=materialRows.Where(r=>(filter<0||filter==(int)r.Item.Kind)&&MaterialCatalog.Matches(r.Item,query)).ToList();
        materialList.ItemsSource=items;
        materialList.SelectedItem=items.Find(r=>r.Item.Key==selected);
        if(focus!=null&&materialList.SelectedItem!=null)materialList.ScrollIntoView(materialList.SelectedItem);
        materialCount.Text=items.Count.ToString();
        materialBlank.Visibility=items.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(items.Count>0)return;
        bool restricted=filter>=0||query.Length!=0||selectedCategory!=null||pinnedOnly;
        materialFolderSetup!.Visibility=restricted?Visibility.Collapsed:Visibility.Visible;
        materialReset!.Visibility=restricted?Visibility.Visible:Visibility.Collapsed;
        materialsEmpty.Text=query!=""||filter>=0?T("Совпадений нет","Збігів немає"):pinnedOnly?T("Закрепляйте материалы через ПКМ","Закріплюйте матеріали через ПКМ"):
            T("Перетащите файлы сюда или нажмите «Добавить»","Перетягніть файли сюди або натисніть «Додати»");
    }
}

