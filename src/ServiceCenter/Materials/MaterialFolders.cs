// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    static readonly string[] folderIcons=["\uE8B7","\uE8D6","\uE714","\uE736","\uE787","\uEB9F","\uE789","\uE734"];
    static readonly string[] folderColors=["#20D6CE","#79AFFF","#FFBC61","#CB9CF5","#89DB8D","#FF8793","#F8DF76"];
    static readonly string[] folderDark=["#007771","#205CA7","#975300","#763BA0","#267131","#A92E42","#826700"];
    readonly HashSet<Guid> folded=[];
    List<Category> VisibleFolders()=>state.Categories.Where(c=>MaterialCatalog.Visible(state,c)).ToList();
    Brush FolderBrush(int color)=>(Brush)new BrushConverter().ConvertFromString((surface is SolidColorBrush {Color.G:>160}?folderDark:folderColors)[Math.Clamp(color,0,6)])!;
    void SelectFolder(Guid? id,bool pinned=false)
    {
        selectedCategory=id;pinnedOnly=pinned;
        materialQuery.Clear();materialFilter.SelectedIndex=0;
        if(id.HasValue)foreach(var c in MaterialCatalog.Chain(state,id))folded.Remove(c.Id);
        RefreshFolders();RefreshMaterials();
    }
    void RefreshFolders()
    {
        folders.Children.Clear();
        var visible=VisibleFolders();
        if(selectedCategory!=null&&!visible.Any(c=>c.Id==selectedCategory))selectedCategory=null;
        void Row(string label,string glyph,Brush tint,Category? folder,int depth,bool favorites=false)
        {
            bool active=folder?.Id==selectedCategory&&favorites==pinnedOnly;
            var row=new StackPanel{Width=folders.Width,Orientation=Orientation.Horizontal,Height=29,
                Background=active?(Brush)FindResource("AppInput"):Brushes.Transparent};
            double indent=Math.Min(depth*10,40);
            bool children=folder!=null&&visible.Any(c=>c.Parent==folder.Id);
            var icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),Foreground=tint,
                FontSize=15,Width=23,Margin=new Thickness(indent+5,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(icon);
            var button=Compact(label,folder==null?label:MaterialCatalog.Breadcrumb(state,folder),()=>SelectFolder(folder?.Id,favorites));
            button.HorizontalContentAlignment=HorizontalAlignment.Left;button.Padding=new Thickness(2,0,1,0);
            button.BorderBrush=Brushes.Transparent;button.BorderThickness=new Thickness(0);button.Background=Brushes.Transparent;button.Margin=new Thickness(0);
            button.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            button.Tag=folder?.Id.ToString()??(favorites?"Favorites":"AllMaterials");
            if(active)button.Foreground=tint;
            button.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=row,
                Converter=new FolderWidth(30+indent+(children?25:0))});
            row.Children.Add(button);
            icon.MouseLeftButtonDown+=(_,e)=>{SelectFolder(folder?.Id,favorites);e.Handled=true;};
            if(folder!=null)
            {
                row.AllowDrop=true;
                row.DragOver+=(_,e)=>MaterialDragOver(e);
                row.Drop+=(_,e)=>MaterialDrop(e,folder.Id);
                if(children)
                {
                    var toggle=Compact(folded.Contains(folder.Id)?"›":"⌄",T("Вложенные папки","Вкладені папки"),()=>{
                        if(!folded.Remove(folder.Id))folded.Add(folder.Id);RefreshFolders();});
                    toggle.Background=Brushes.Transparent;toggle.BorderBrush=Brushes.Transparent;toggle.Width=22;toggle.MinWidth=0;toggle.Margin=new Thickness(0);toggle.Padding=new Thickness(0);
                    row.Children.Add(toggle);
                }
                row.ContextMenu=new ContextMenu();
                MaterialChoice(row.ContextMenu,T("Изменить папку…","Змінити папку…"),()=>FolderEditor(folder,folder.Parent));
                MaterialChoice(row.ContextMenu,T("Создать вложенную папку…","Створити вкладену папку…"),()=>FolderEditor(null,folder.Id));
                MaterialChoice(row.ContextMenu,T("Добавить файлы…","Додати файли…"),()=>{SelectFolder(folder.Id);PickMaterials();});
                MaterialChoice(row.ContextMenu,T("В корзину","До кошика"),()=>TrashFolder(folder));
            }
            folders.Children.Add(row);
        }
        Row(T("Все материалы","Усі матеріали"),"\uE8A9",FolderBrush(0),null,0);
        Row(T("Избранное","Обране"),"\uE735",FolderBrush(2),null,0,true);
        HashSet<Guid> shown=[];
        void Visit(Guid? parent,int depth)
        {
            foreach(var c in visible.Where(c=>c.Parent==parent))
            {
                if(!shown.Add(c.Id))continue;
                Row(c.Name,folderIcons[Math.Clamp(c.Icon,0,7)],FolderBrush(c.Color),c,depth);
                if(!folded.Contains(c.Id))Visit(c.Id,depth+1);
            }
        }
        Visit(null,0);
    }
    sealed class FolderWidth(double offset):System.Windows.Data.IValueConverter
    {
        public object Convert(object value,Type type,object p,System.Globalization.CultureInfo culture)=>Math.Max(15,(double)value-offset);
        public object ConvertBack(object value,Type type,object p,System.Globalization.CultureInfo culture)=>System.Windows.Data.Binding.DoNothing;

    }
    void NewCategory()=>FolderEditor(null,null);
    void FolderEditor(Category? edit,Guid? parent)
    {
        var candidates=VisibleFolders().Where(c=>edit==null||!MaterialCatalog.Chain(state,c.Id).Any(a=>a.Id==edit.Id)).ToList();
        var select=Options(new[]{T("Верхний уровень","Верхній рівень")}.Concat(candidates.Select(c=>MaterialCatalog.Breadcrumb(state,c))).ToArray(),
            candidates.FindIndex(c=>c.Id==parent)+1);
        var name=new TextBox{Text=edit?.Name??"",Margin=new Thickness(3),MaxLength=100};
        int color=Math.Clamp(edit?.Color??0,0,6),glyph=Math.Clamp(edit?.Icon??0,0,7);
        var icons=new WrapPanel();var colors=new WrapPanel();
        void Palette()
        {
            icons.Children.Clear();colors.Children.Clear();
            for(int n=0;n<folderIcons.Length;n++)
            {
                int k=n;
                var b=Compact(folderIcons[k],T("Значок ","Значок ")+(k+1),()=>{glyph=k;Palette();});
                b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.Foreground=FolderBrush(color);
                b.FontSize=18;b.Width=40;b.Height=36;b.BorderThickness=new Thickness(glyph==k?2:0);b.BorderBrush=glyph==k?FolderBrush(color):Brushes.Transparent;
                icons.Children.Add(b);
            }
            for(int n=0;n<folderColors.Length;n++)
            {
                int k=n;
                var b=Compact("●",T("Цвет ","Колір ")+(k+1),()=>{color=k;Palette();});
                b.Foreground=FolderBrush(k);b.FontSize=20;b.Width=40;b.Height=36;b.BorderThickness=new Thickness(color==k?2:0);b.BorderBrush=color==k?b.Foreground:Brushes.Transparent;
                colors.Children.Add(b);
            }
        }
        Palette();
        var form=Stack(Text(edit?.Name??T("Новая категория","Нова категорія")),name,Text(T("Расположение","Розташування")),select,
            Text(T("Значок и цвет","Значок і колір")),icons,colors);
        form.Children.Add(Button(edit==null?T("Создать","Створити"):T("Сохранить","Зберегти"),()=>{
            string title=name.Text.Trim();
            Guid? target=select.SelectedIndex>0?candidates[select.SelectedIndex-1].Id:null;
            if(title==""||state.Categories.Any(c=>c!=edit&&!c.Deleted&&c.Parent==target&&string.Equals(c.Name,title,StringComparison.CurrentCultureIgnoreCase)))
            {status.Text=T("Введите уникальное название папки","Введіть унікальну назву папки");return;}
            var folder=edit??new Category();
            folder.Name=title;folder.Parent=target;folder.Color=color;folder.Icon=glyph;
            if(edit==null)state.Categories.Add(folder);
            SelectFolder(folder.Id);Persist();
            if(edit==null)
            {
                ShowNotice(NoticeLevel.Success,T("Папка создана","Папку створено"),folder.Name);
                FolderEditor(folder,target);
            }
            else Presenter();
        }));
        if(edit!=null)form.Children.Add(Button(T("В корзину","До кошика"),()=>TrashFolder(edit)));
        center.Content=form;name.Focus();
    }
    void TrashFolder(Category folder)
    {
        folder.Deleted=true;SelectFolder(null);
        AddHistory(T("Папка в корзине · ","Папка у кошику · ")+folder.Name);
        Persist();Presenter();
    }
    void RestoreFolder(Category folder)
    {
        if(folder.Parent is Guid parent&&!VisibleFolders().Any(c=>c.Id==parent))folder.Parent=null;
        folder.Deleted=false;
    }
    void ForgetFolder(Category folder)
    {
        foreach(var node in state.Categories.Where(c=>c.Parent==folder.Id))node.Parent=folder.Parent;
        foreach(var m in state.Materials)m.Folders.Remove(folder.Id);
        state.Categories.Remove(folder);
        RefreshFolders();RefreshMaterials();
    }
}

