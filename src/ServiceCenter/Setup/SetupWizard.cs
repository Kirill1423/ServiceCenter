// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ServiceCenter;

internal sealed class SetupWizard : Window
{
    readonly ComputerSetup initial;
    readonly List<ProjectionProfile> profiles;
    readonly Func<List<DisplayInfo>> displays;
    readonly Func<ComputerSetup,Task> commit;
    readonly bool firstRun;
    ComputerSetup draft;
    bool customProfile,saving;
    int step;
    TextBlock error=null!;
    TextBox? nameField;

    public static bool Start(StateStore store)
    {
        var fresh=store.Load();
        var wizard=new SetupWizard(fresh,true,DisplayInfo.All,choice=>{
            if(!store.IsFirstRun)throw new IOException("Профиль уже существует / Профіль уже існує");
            if(choice.Language=="uk")
            {
                string[] names=["Розклад","Недільна школа","Причастя","Оголошення"];
                for(int i=0;i<names.Length;i++)fresh.Categories[i].Name=names[i];
                fresh.ProjectionProfiles[0].Name="Оригінал";
                fresh.ProjectionProfiles[1].Name="Зала";
            }
            choice.Save(fresh,store);
            return Task.CompletedTask;
        });
        return wizard.ShowDialog()==true;
    }

    internal SetupWizard(AppState state,bool first,Func<List<DisplayInfo>> screens,Func<ComputerSetup,Task> save)
    {
        MainWindow.EnsureDesignResources(Application.Current);
        firstRun=first;displays=screens;commit=save;
        profiles=state.ProjectionProfiles;
        initial=draft=ComputerSetup.From(state);
        Width=Math.Min(724,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(646,SystemParameters.WorkArea.Height-24);
        WindowStartupLocation=first?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
        ResizeMode=ResizeMode.NoResize;ShowInTaskbar=first;
        FontSize=14;Foreground=Brush("AppText");Background=Brush("AppBackground");
        UiAppearance.Configure(this,false);
        Resources["ScrollRailBrush"]=Brush("AppBackground");Resources["ScrollGripBrush"]=Brush("AppMuted");
        Resources["ScrollActiveBrush"]=Brush("AppAccent");
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/ServiceCenter;component/ScrollStyles.xaml",UriKind.Relative)});
        Closing+=(_,e)=>{if(saving)e.Cancel=true;};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&!saving&&e.OriginalSource is not ComboBox{IsDropDownOpen:true})Close();};
        Render();
    }

    string T(string ru,string uk)=>draft.Language=="uk"?uk:ru;
    Brush Brush(string key)=>(Brush)FindResource(key);
    TextBlock Line(string text,double size=14,bool muted=false,bool bold=false)=>new()
    {
        Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,Foreground=Brush(muted?"AppMuted":"AppText"),
        FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center
    };
    Button ActionButton(string tag,string label,Action action,bool primary=false)
    {
        var button=new Button{Tag=tag,Content=label,MinHeight=35};
        if(primary)button.Style=(Style)FindResource("AccentButton");
        button.Click+=(_,_)=>action();UiMotion.ButtonFeedback(button);
        AutomationProperties.SetName(button,label);
        return button;
    }
    static void Docked(DockPanel parent,UIElement child,Dock edge)
    {
        DockPanel.SetDock(child,edge);parent.Children.Add(child);
    }
    void Render()
    {
        Title=BuildInfo.Product+" · "+T("Первоначальная настройка","Початкове налаштування");
        nameField=null;
        var root=new DockPanel{Margin=new Thickness(28,18,28,18)};
        var header=new DockPanel{Margin=new Thickness(0,0,0,18)};
        Docked(header,new Image{Source=MainWindow.BrandImage(48),Width=36,Height=36,Margin=new Thickness(0,0,12,0)},Dock.Left);
        var languages=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var lang in new[]{"ru","uk"})
        {
            var langButton=ActionButton("Language-"+lang,lang=="ru"?"Русский":"Українська",
                ()=>{draft=draft with{Language=lang};Render();},lang==draft.Language);
            langButton.Padding=new Thickness(11,5,11,5);
            languages.Children.Add(langButton);
        }
        Docked(header,languages,Dock.Right);
        header.Children.Add(Line(BuildInfo.Product+" — "+BuildInfo.Subtitle(draft.Language),18,false,true));
        Docked(root,header,Dock.Top);

        var progress=new Grid{Margin=new Thickness(0,0,0,19)};
        string[] stages=[T("Компьютер","Комп’ютер"),T("Экран и песни","Екран і пісні"),T("Проверка","Перевірка")];
        for(int i=0;i<stages.Length;i++)
        {
            progress.ColumnDefinitions.Add(new ColumnDefinition());
            var label=Line((i+1)+"   "+stages[i],13,i!=step,true);
            if(i==step)label.Foreground=Brush("AppAccent");
            var marker=new Border{BorderThickness=new Thickness(0,0,0,3),BorderBrush=Brush(i<=step?"AppAccent":"AppBorder"),
                Margin=new Thickness(2,0,2,0),Padding=new Thickness(0,0,0,8),Child=label};
            Grid.SetColumn(marker,i);progress.Children.Add(marker);
        }
        Docked(root,progress,Dock.Top);
        var footer=new DockPanel{LastChildFill=false,Margin=new Thickness(0,12,0,0)};
        if(step>0)Docked(footer,ActionButton("Back",T("Назад","Назад"),()=>{step--;Render();}),Dock.Left);
        if(!firstRun)Docked(footer,ActionButton("Cancel",T("Отмена","Скасувати"),Close),Dock.Left);
        else if(step==0)
        {
            var skip=ActionButton("Skip",T("Пропустить","Пропустити"),()=>_=Complete(true));
            skip.ToolTip=T("Один компьютер, только предпросмотр. Мастер доступен в общих настройках.",
                "Один комп’ютер, лише попередній перегляд. Майстер доступний у загальних налаштуваннях.");
            Docked(footer,skip,Dock.Left);
        }
        var next=ActionButton("Next",step<2?T("Далее","Далі"):firstRun?T("Открыть программу","Відкрити програму"):T("Сохранить","Зберегти"),Next,true);
        next.MinWidth=112;next.IsDefault=true;
        Docked(footer,next,Dock.Right);Docked(root,footer,Dock.Bottom);
        error=Line("",13);error.Foreground=new SolidColorBrush(Color.FromRgb(255,151,131));
        error.Visibility=Visibility.Collapsed;error.Tag="SetupError";Docked(root,error,Dock.Bottom);
        var body=new StackPanel();
        switch(step){case 0:RolePage(body);break;case 1:OutputPage(body);break;default:Review(body);break;}
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Content=root;
    }
    void Problem(string reason){error.Text=reason;error.Visibility=Visibility.Visible;}
    void Next()
    {
        if(step==0)
        {
            if(string.IsNullOrWhiteSpace(draft.Name)||draft.Name.Trim().Length>48||draft.Name.Any(char.IsControl))
            {
                Problem(T("Введите название компьютера до 48 символов.","Введіть назву комп’ютера до 48 символів."));nameField?.Focus();return;
            }
            draft=draft with{Name=draft.Name.Trim()};
        }
        if(step==2){_=Complete(false);return;}
        step++;Render();
    }
    async Task Complete(bool skip)
    {
        if(saving)return;
        var selection=skip?initial with{Language=draft.Language,Role=ComputerRole.Standalone,Device="",Automatic=false}:draft;
        if(selection.Device!=""&&displays().All(d=>d.Primary||d.Device!=selection.Device)&&selection.Device!=initial.Device)
        {
            step=1;Render();Problem(T("Выбранный экран отключён. Выберите другой экран или предпросмотр.",
                "Вибраний екран відключено. Виберіть інший екран або попередній перегляд."));return;
        }
        saving=true;IsEnabled=false;
        try {await commit(selection);}
        catch(Exception ex)
        {
            Problem(T("Настройки не сохранены. ","Налаштування не збережено. ")+ex.Message);return;
        }
        finally {saving=false;IsEnabled=true;}
        DialogResult=true;
    }

    void RolePage(StackPanel body)
    {
        body.Children.Add(Line(T("Как будет работать этот компьютер?","Як працюватиме цей комп’ютер?"),23,false,true));
        var subtitle=Line(T("Роль определяет обмен песнями. Оформление экрана выбирается отдельно.",
            "Роль визначає обмін піснями. Оформлення екрана вибирається окремо."),14,true);
        subtitle.Margin=new Thickness(0,4,0,12);body.Children.Add(subtitle);
        foreach(var role in Enum.GetValues<ComputerRole>())
        {
            bool selected=role==draft.Role;
            var title=(draft with{Role=role}).RoleTitle;
            string detail=role switch
            {
                ComputerRole.Primary=>T("Хранит исходные тексты для сравнения. Обычно выводит песни в зал.",
                    "Зберігає вихідні тексти для порівняння. Зазвичай показує пісні в залі."),
                ComputerRole.Secondary=>T("Сверяет песни с основным ПК. Подходит для титров с хромакеем.",
                    "Звіряє пісні з основним ПК. Підходить для титрів із хромакеєм."),
                _=>T("Работает со своей библиотекой без обмена песнями с другим ПК.",
                    "Працює зі своєю бібліотекою без обміну піснями з іншим ПК.")
            };
            var button=ActionButton("Role-"+role,title,()=>{
                draft=draft with{Role=role};
                if(firstRun&&!customProfile)
                    draft=draft with{Profile=profiles.FirstOrDefault(p=>role==ComputerRole.Secondary?p.LowerThird:p.Songs=="large")??initial.Profile};
                Render();
                roleButtons[role].Focus();
            });
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(15,11,15,11);
            button.Margin=new Thickness(1,4,1,4);
            button.BorderBrush=Brush(selected?"AppAccent":"AppBorder");
            if(selected)button.Background=new SolidColorBrush(Color.FromRgb(19,50,57));
            var panel=new DockPanel();
            var icon=MainWindow.CreateDesignIcon(role switch{ComputerRole.Primary=>"lucide-monitor",ComputerRole.Secondary=>"lucide-layers",_=>"fluent-folder"},22);
            Docked(panel,new ContentControl{Content=icon,Margin=new Thickness(0,0,14,0),VerticalAlignment=VerticalAlignment.Center,
                Foreground=Brush(selected?"AppAccent":"AppMuted")},Dock.Left);
            var tick=Line(selected?"✓":"○",20);tick.Foreground=Brush(selected?"AppAccent":"AppMuted");tick.Margin=new Thickness(10,0,0,0);
            Docked(panel,tick,Dock.Right);
            var copy=new StackPanel();
            copy.Children.Add(Line(title,16,false,true));copy.Children.Add(Line(detail,13,true));panel.Children.Add(copy);
            button.Content=panel;body.Children.Add(button);
            roleButtons[role]=button;
            AutomationProperties.SetItemStatus(button,selected?T("Выбрано","Вибрано"):"");
        }
        var label=Line(T("Название компьютера в программе","Назва комп’ютера в програмі"),14,false,true);
        label.Margin=new Thickness(2,13,0,4);body.Children.Add(label);
        nameField=new TextBox{Text=draft.Name,MaxLength=48,Tag="ComputerName",MinHeight=36,Padding=new Thickness(10,6,10,6)};
        AutomationProperties.SetName(nameField,label.Text);
        nameField.TextChanged+=(sender,_)=>draft=draft with{Name=((TextBox)sender).Text};
        body.Children.Add(nameField);
    }

    readonly Dictionary<ComputerRole,Button> roleButtons=new();

    sealed record DisplayChoice(string Device,bool Automatic,string Label)
    {
        public override string ToString()=>Label;
    }
    List<DisplayChoice> ScreenOptions()
    {
        var options=new List<DisplayChoice>{
            new("",true,T("Автоматически при запуске","Автоматично під час запуску")),
            new("",false,T("Только предпросмотр","Лише попередній перегляд"))
        };
        foreach(var d in displays().Where(d=>!d.Primary))
            options.Add(new(d.Device,false,d.ToString()));
        if(draft.Device!=""&&!options.Any(m=>m.Device==draft.Device))
            options.Add(new(draft.Device,false,draft.Device+T(" · недоступен"," · недоступний")));
        return options;
    }
    DisplayChoice Selected(List<DisplayChoice> choices)=>choices.First(m=>m.Device==draft.Device&&(draft.Device!=""||draft.Automatic==m.Automatic));
    string ProfileName(ProjectionProfile p)=>firstRun&&draft.Language=="uk"?
        p.Name switch{"Зал"=>"Зала","Оригинал"=>"Оригінал",_=>p.Name}:p.Name;

    void OutputPage(StackPanel body)
    {
        body.Children.Add(Line(T("Вывод и библиотека песен","Виведення та бібліотека пісень"),23,false,true));
        var options=ScreenOptions();
        var screens=new ComboBox{ItemsSource=options,SelectedItem=Selected(options),Tag="SetupDisplay"};
        var styles=new ComboBox{ItemsSource=profiles.Select(ProfileName).ToArray(),SelectedIndex=profiles.FindIndex(p=>p.Id==draft.Profile.Id),Tag="SetupProfile"};
        var columns=new Grid{Margin=new Thickness(0,15,0,0)};
        columns.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});
        columns.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
        void Field(int col,string label,ComboBox box)
        {
            AutomationProperties.SetName(box,label);
            var field=new StackPanel{Margin=new Thickness(0,0,col==0?10:0,0)};
            field.Children.Add(Line(label,14,false,true));field.Children.Add(box);
            Grid.SetColumn(field,col);columns.Children.Add(field);
        }
        Field(0,T("Экран вывода","Екран виведення"),screens);Field(1,T("Оформление","Оформлення"),styles);body.Children.Add(columns);
        var note=Line("",13,true);note.Margin=new Thickness(2,2,0,12);body.Children.Add(note);
        void ScreenHint()
        {
            note.Text=draft.Device!=""?T("После сохранения на выбранном экране появится фон.","Після збереження на вибраному екрані з’явиться тло."):
                !draft.Automatic?T("Проектор не запустится. Материалы останутся в окне оператора.","Проєктор не запуститься. Матеріали залишаться у вікні оператора."):
                displays().FirstOrDefault(d=>!d.Primary) is {} auto?T("При запуске откроется фон на ","Під час запуску відкриється тло на ")+auto:
                T("Второго экрана пока нет. Можно продолжить и подключить его позже.",
                  "Другого екрана поки немає. Можна продовжити та підключити його пізніше.");
        }
        ScreenHint();
        screens.SelectionChanged+=(_,_)=>{if(screens.SelectedItem is DisplayChoice m){draft=draft with{Device=m.Device,Automatic=m.Automatic};ScreenHint();}};
        var profileHint=Line("",14,true);
        var preview=new Viewbox{Width=208,Height=117,Tag="SetupPreview",Stretch=Stretch.Uniform};
        void ProfileHint()
        {
            var text=T("В начале сотворил Бог небо и землю.","На початку створив Бог небо та землю.");
            var row=new BibleRow(new BibleVerse("10",1,1,text),T("Бытие 1:1","Буття 1:1"),text);
            var translation=new BibleTranslation("preview","","",draft.Language,"","","",1,1);
            preview.Child=BibleSlides.Render([row],translation,null,draft.Profile,false).Slides[0];
            profileHint.Text=(draft.Profile.LowerThird?
                T("Стихи внизу экрана. ","Вірші внизу екрана. "):T("Стихи на весь экран. ","Вірші на весь екран. "))+
                (draft.Profile.Songs switch{
                    "original"=>T("У песен сохранится исходное оформление.","Пісні збережуть початкове оформлення."),
                    "lower"=>T("Текст песен выводится в виде титров.","Текст пісень виводиться як титри."),
                    _=>T("Текст песен выводится крупным шрифтом.","Текст пісень виводиться великим шрифтом.")});
        }
        ProfileHint();
        styles.SelectionChanged+=(_,_)=>{if(styles.SelectedIndex>=0){customProfile=true;draft=draft with{Profile=profiles[styles.SelectedIndex]};ProfileHint();}};
        var styleCard=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        var previewTitle=Line(T("Пример вывода","Приклад виведення"),16,false,true);
        previewTitle.Margin=new Thickness(0,0,0,5);styleCard.Children.Add(previewTitle);
        styleCard.Children.Add(profileHint);
        if(!firstRun)
        {
            var suggested=profiles.FirstOrDefault(p=>draft.Role==ComputerRole.Secondary?p.LowerThird:p.Songs=="large");
            if(suggested!=null)
            {
                var suggestion=ActionButton("SuggestProfile",T("Выбрать «","Вибрати «")+suggested.Name+"»",()=>styles.SelectedIndex=profiles.IndexOf(suggested));
                suggestion.Visibility=styles.SelectedIndex==profiles.IndexOf(suggested)?Visibility.Collapsed:Visibility.Visible;
                styles.SelectionChanged+=(_,_)=>suggestion.Visibility=styles.SelectedIndex==profiles.IndexOf(suggested)?Visibility.Collapsed:Visibility.Visible;
                suggestion.HorizontalAlignment=HorizontalAlignment.Left;styleCard.Children.Add(suggestion);
            }
        }
        var example=new DockPanel();
        preview.Margin=new Thickness(0,0,16,0);Docked(example,preview,Dock.Left);example.Children.Add(styleCard);
        body.Children.Add(new Border{Style=(Style)FindResource("SettingsCard"),Child=example});
        var folderRow=new DockPanel();
        Docked(folderRow,ActionButton("AddFolder",T("Добавить папку","Додати папку"),ChooseFolders),Dock.Right);
        folderRow.Children.Add(Line(T("Папки презентаций","Папки презентацій"),16,false,true));body.Children.Add(folderRow);
        body.Children.Add(Line(T("PPT, PPTX и PDF. Поиск начнётся после сохранения. Папки можно добавить позже.",
            "PPT, PPTX і PDF. Пошук почнеться після збереження. Папки можна додати пізніше."),13,true));
        foreach(var path in draft.Folders)
        {
            var row=new DockPanel{Margin=new Thickness(0,5,0,0)};
            if(!initial.Folders.Contains(path,StringComparer.OrdinalIgnoreCase))
                Docked(row,ActionButton("RemoveFolder",T("Убрать","Прибрати"),()=>{
                    draft=draft with{Folders=draft.Folders.Where(f=>f!=path).ToArray()};Render();
                }),Dock.Right);
            var name=Line(path);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.ToolTip=path;row.Children.Add(name);
            body.Children.Add(row);
        }
    }
    void ChooseFolders()
    {
        var picker=new OpenFolderDialog{Title=T("Папки презентаций","Папки презентацій"),Multiselect=true};
        if(picker.ShowDialog(this)==true)AddFolders(picker.FolderNames);
    }
    internal void AddFolders(IEnumerable<string> folders)
    {
        draft=draft with{Folders=draft.Folders.Concat(folders.Select(Path.GetFullPath)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()};
        Render();
    }
    void Review(StackPanel body)
    {
        body.Children.Add(Line(T("Проверьте настройки","Перевірте налаштування"),23,false,true));
        var rows=new StackPanel();
        void Row(string label,string value)
        {
            var row=new DockPanel{Margin=new Thickness(0,5,0,5)};
            var key=Line(label,14,true);key.Width=178;Docked(row,key,Dock.Left);
            row.Children.Add(Line(value,14,false,true));rows.Children.Add(row);
        }
        Row(T("Компьютер","Комп’ютер"),draft.Name);
        Row(T("Роль","Роль"),draft.RoleTitle);
        Row(T("Экран вывода","Екран виведення"),Selected(ScreenOptions()).Label);
        Row(T("Оформление","Оформлення"),ProfileName(draft.Profile));
        Row(T("Папки презентаций","Папки презентацій"),draft.Folders.Length==0?T("Позже","Пізніше"):string.Join("\n",draft.Folders));
        body.Children.Add(new Border{Style=(Style)FindResource("SettingsCard"),Child=rows,Margin=new Thickness(0,16,0,14)});
        var check=new CheckBox{Tag="StartupCheck",Content=T("Проверять обновления при запуске","Перевіряти оновлення під час запуску"),
            IsChecked=draft.CheckUpdates,Margin=new Thickness(0,2,0,12),Foreground=Brush("AppText")};
        check.Click+=(_,_)=>draft=draft with{CheckUpdates=check.IsChecked==true};body.Children.Add(check);
        if(draft.Role!=ComputerRole.Standalone)
            body.Children.Add(Line(T("Связь между компьютерами настраивается в разделе «Компьютеры».",
                "Зв’язок між комп’ютерами налаштовується в розділі «Комп’ютери»."),14,true));
        body.Children.Add(Line(T("Мастер доступен в «Настройки → Общие». Джарвис и субтитры устанавливаются отдельно в разделе «Компоненты».",
            "Майстер доступний у «Налаштування → Загальні». Джарвіс і субтитри встановлюються окремо в розділі «Компоненти»."),14,true));
    }
}
