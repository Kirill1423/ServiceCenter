// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    void ProjectionSettings(StackPanel form)
    {
        var draft=state.ActiveProjection.Normalize();
        var profiles=new ComboBox{ItemsSource=state.ProjectionProfiles,SelectedItem=state.ActiveProjection,
            Margin=new Thickness(3),Tag="ProjectionProfiles"};
        var active=Text("",true);active.Margin=new Thickness(3,0,3,4);
        var error=Text("");error.Foreground=Brushes.OrangeRed;error.Visibility=Visibility.Collapsed;
        var preview=new Viewbox{Tag="ProjectionPreview",Height=178,Stretch=Stretch.Uniform,Margin=new Thickness(0,6,0,6)};
        var sample=Options([T("Выбранный стих","Вибраний вірш"),T("Короткий стих","Короткий вірш"),
            T("Длинный стих","Довгий вірш"),T("Песня","Пісня"),T("Скрыто","Приховано")],0);
        sample.Tag="ProjectionSample";
        var section=Options([T("Режим показа","Режим показу"),T("Текст и отступы","Текст і відступи"),
            T("Фон экрана","Тло екрана"),T("Ссылка и Библия","Посилання та Біблія"),T("Нижние титры","Нижні титри")],0);
        section.Tag="ProjectionSection";
        var fields=new StackPanel();
        var name=new TextBox{MaxLength=60,Tag="ProjectionName",Margin=new Thickness(3)};
        var saveRow=new DockPanel{Visibility=Visibility.Collapsed};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(130)};
        var errors=new Dictionary<string,string>();
        bool loading=false;
        PresenterDocument? preparing=null,unavailable=null;
        Button apply=null!,copy=null!;
        apply=Button(T("Применить","Застосувати"),()=>_=Save(false));
        apply.Tag="ApplyProjection";apply.Style=(Style)FindResource("AccentButton");
        copy=Button(T("Сохранить копию","Зберегти копію"),()=>_=Save(true));copy.Tag="SaveProjectionCopy";
        void Message(string message)
        {
            error.Text=message;error.Visibility=message==""?Visibility.Collapsed:Visibility.Visible;
        }
        async Task PreviewLyrics(PresenterDocument doc)
        {
            preparing=doc;
            try
            {
                await PrepareSongStyle(doc,draft with{},preparationLifetime.Token);
                if(doc.SongLines==null)unavailable=doc;
                if(doc==presenterDocument&&form.IsLoaded&&!closingWindow)Later();
            }
            catch(OperationCanceledException){}
            finally{preparing=null;}
        }
        void Refresh()
        {
            timer.Stop();
            if(errors.Count!=0){Message(errors.Values.First());return;}
            try
            {
                var p=draft.Normalize();
                active.Text=T("На этом компьютере · ","На цьому комп’ютері · ")+state.ActiveProjection.Name+
                    (draft!=state.ActiveProjection?T("    ·    Предпросмотр","    ·    Перегляд"):"");
                var selected=SelectedBibleRows().FirstOrDefault();
                if(sample.SelectedIndex==4)
                    preview.Child=new Canvas{Width=1920,Height=1080,Background=BibleSlides.Background(p with{
                        Background=p.IdleColor,BackgroundImage=p.IdleImage,Gradient=false})};
                else if(sample.SelectedIndex==3)
                {
                    var doc=state.BiblePreviewActive?null:presenterDocument;
                    if(doc!=null&&p.Songs!="original"&&doc.SongLines==null&&doc!=unavailable)
                    {
                        preview.Child=Text(T("Читаю текст песни…","Читаю текст пісні…"));
                        if(preparing==null)_=PreviewLyrics(doc);
                        return;
                    }
                    if(doc!=null&&(p.Songs=="original"||doc.SongLines==null||string.IsNullOrWhiteSpace(doc.SongLines[previewSlide])))
                    {
                        var slide=doc.OriginalSlides?[previewSlide]??doc.Slides[previewSlide];
                        preview.Child=new Image{Source=SlideBitmap.Source(slide,768),Width=1920,Height=1080};
                    }
                    else preview.Child=BibleSlides.Song(doc?.SongLines?[previewSlide]??T("Славьте Господа, все народы,\nпойте Ему хвалу!","Славте Господа, всі народи,\nспівайте Йому хвалу!"),p);
                }
                else
                {
                    var row=selected;
                    if(sample.SelectedIndex!=0||row==null||string.IsNullOrWhiteSpace(row.Primary))
                    {
                        bool longer=sample.SelectedIndex==2;
                        string verse=longer?"І створив Бог світила великі обидва, світило велике, щоб воно керувало днем, і світило мале, щоб керувало ніччю, а також зорі.":"На початку створив Бог небо та землю.";
                        int n=longer?16:1;
                        row=new BibleRow(new BibleVerse("10",1,n,verse),"Буття 1:"+n,verse);
                    }
                    var translations=bible.Translations();
                    var primary=translations.FirstOrDefault(t=>t.Id==state.BiblePrimary)??new BibleTranslation("preview","","","uk","","","",1,1);
                    var other=sample.SelectedIndex==0?translations.FirstOrDefault(t=>t.Id==state.BibleSecondary):null;
                    preview.Child=BibleSlides.Render([row],primary,other,p,state.BibleParallel&&state.BibleOutputParallel).Slides[0];
                }
                Message("");
            }
            catch(Exception ex){Message(ex.Message);}
        }
        void Later(){timer.Stop();timer.Start();}
        timer.Tick+=(_,_)=>Refresh();form.Unloaded+=(_,_)=>timer.Stop();form.Loaded+=(_,_)=>Refresh();
        void Invalid(string key,string? value)
        {
            if(value==null)errors.Remove(key);else errors[key]=value;
            apply.IsEnabled=copy.IsEnabled=errors.Count==0;
            section.IsEnabled=errors.Count==0;
            Later();
        }
        async Task Save(bool duplicate)
        {
            if(errors.Count!=0)return;
            if(duplicate&&(string.IsNullOrWhiteSpace(name.Text)||state.ProjectionProfiles.Any(p=>p.Name.Equals(name.Text.Trim(),StringComparison.OrdinalIgnoreCase))))
            {Message(T("Введите новое имя профиля.","Введіть нове ім’я профілю."));return;}
            form.IsEnabled=false;
            try
            {
                if(!await SaveProjection(duplicate?draft with{Name=name.Text.Trim()}:draft,duplicate))return;
                loading=true;profiles.ItemsSource=state.ProjectionProfiles;profiles.SelectedItem=state.ActiveProjection;
                LoadDraft();
                ShowNotice(NoticeLevel.Success,T("Профиль применён","Профіль застосовано"),state.ActiveProjection.Name);
            }
            catch(OperationCanceledException)when(closingWindow){}
            catch(Exception ex){Message(ex.Message);}
            finally{form.IsEnabled=true;loading=false;}
        }
        void LoadDraft()
        {
            draft=(profiles.SelectedItem as ProjectionProfile??state.ActiveProjection).Normalize();
            saveRow.Visibility=Visibility.Collapsed;errors.Clear();
            apply.IsEnabled=copy.IsEnabled=section.IsEnabled=true;
            Fields();Refresh();
        }
        void Delete()
        {
            if(draft.Id==state.ProjectionProfileId){Message(T("Сначала примените другой профиль.","Спочатку застосуйте інший профіль."));return;}
            var remove=draft.Id;
            AppDialogs.Confirm(this,T("Удалить профиль?","Видалити профіль?"),draft.Name,()=>{
                var old=state.ProjectionProfiles;state.ProjectionProfiles=old.Where(p=>p.Id!=remove).ToList();
                if(!TryPersist()){state.ProjectionProfiles=old;return;}
                loading=true;profiles.ItemsSource=state.ProjectionProfiles;profiles.SelectedItem=state.ActiveProjection;loading=false;LoadDraft();
            },state.Language=="uk");
        }
        static void Right(DockPanel panel,FrameworkElement child){DockPanel.SetDock(child,Dock.Right);panel.Children.Add(child);}
        var top=new DockPanel();
        var menu=new ContextMenu();
        MaterialChoice(menu,T("Сохранить как…","Зберегти як…"),()=>{
            saveRow.Visibility=Visibility.Visible;name.Text=draft.Name+" 2";name.Focus();name.SelectAll();
        });
        MaterialChoice(menu,T("Отменить правки","Скасувати зміни"),LoadDraft);
        MaterialChoice(menu,T("Взять за основу «Зал»","Взяти за основу «Залу»"),()=>Preset(ProjectionProfile.Hall()));
        MaterialChoice(menu,T("Взять за основу «Хромакей»","Взяти за основу «Хромакей»"),()=>Preset(ProjectionProfile.Chroma()));
        MaterialChoice(menu,T("Удалить профиль…","Видалити профіль…"),Delete);
        var more=Button("⋯",()=>{});more.Tag="ProjectionMenu";more.ContextMenu=menu;
        more.Click+=(_,_)=>PopupMenu(more,menu);more.ToolTip=T("Сохранить как, восстановить или удалить","Зберегти як, відновити або видалити");
        Right(top,more);Right(top,apply);top.Children.Add(profiles);
        Right(saveRow,Button("×",()=>saveRow.Visibility=Visibility.Collapsed));Right(saveRow,copy);saveRow.Children.Add(name);
        var options=new Grid();
        options.ColumnDefinitions.Add(new());options.ColumnDefinitions.Add(new());
        Grid.SetColumn(sample,1);options.Children.Add(section);options.Children.Add(sample);
        foreach(var part in new UIElement[]{active,top,saveRow,options,preview,error,fields})form.Children.Add(part);
        profiles.SelectionChanged+=(_,_)=>{if(!loading)LoadDraft();};
        sample.SelectionChanged+=(_,_)=>Refresh();
        section.SelectionChanged+=(_,_)=>{Fields();Refresh();};
        void Preset(ProjectionProfile preset)
        {
            LoadDraft();draft=preset.Normalize() with{Id=draft.Id,Name=draft.Name};
            Fields();Refresh();
        }
        void Row(string label,FrameworkElement element)
        {
            var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new(){Width=new GridLength(1.18,GridUnitType.Star)});
            var caption=Text(label,true);caption.VerticalAlignment=VerticalAlignment.Center;caption.Margin=new Thickness(3,1,6,1);
            row.Children.Add(caption);Grid.SetColumn(element,1);row.Children.Add(element);fields.Children.Add(row);
            System.Windows.Automation.AutomationProperties.SetName(element,label);
        }
        void Choice(string key,string label,string[] choices,int initial,Action<int> change)
        {
            var input=Options(choices,initial);input.Tag=key;
            input.SelectionChanged+=(_,_)=>{if(input.SelectedIndex<0)return;change(input.SelectedIndex);Later();};
            Row(label,input);
        }
        void Toggle(string key,string label,bool initial,Action<bool> change)
        {
            var input=new CheckBox{Content=label,IsChecked=initial,Tag=key,Margin=new Thickness(4,6,3,6)};
            input.Click+=(_,_)=>{change(input.IsChecked==true);Later();};fields.Children.Add(input);
        }
        void Number(string key,string label,int current,int min,int max,Action<int> change)
        {
            var box=new TextBox{Text=current.ToString(),Margin=new Thickness(3),Tag=key,ToolTip=$"{min}–{max}",MaxLength=4,MaxLines=1};
            box.TextChanged+=(_,_)=>{
                bool ok=int.TryParse(box.Text,out int n)&&n>=min&&n<=max;
                if(ok)change(n);
                Invalid(key,ok?null:label+" · "+min+"–"+max);
            };
            Row(label,box);
        }
        void ColorField(string key,string label,string initial,Action<string> change)
        {
            var line=new DockPanel();
            var box=new TextBox{Text=initial,Tag=key,Margin=new Thickness(3),MaxLength=7};
            var chip=new Border{Width=26,Height=22,CornerRadius=new CornerRadius(4),Background=BibleSlides.Paint(initial),
                BorderBrush=muted,BorderThickness=new Thickness(1),Margin=new Thickness(4)};
            var palette=new ContextMenu();chip.ContextMenu=palette;
            foreach(var value in new[]{"#000000","#00B050","#FFFFFF","#FFF1F7","#0D4E0F","#133F34","#163450","#EDC76A"})
            {
                var entry=MaterialChoice(palette,value,()=>box.Text=value);
                entry.Icon=new Border{Width=14,Height=14,Background=BibleSlides.Paint(value)};
            }
            chip.Cursor=System.Windows.Input.Cursors.Hand;chip.MouseLeftButtonUp+=(_,_)=>{palette.PlacementTarget=chip;palette.IsOpen=true;};
            Right(line,chip);line.Children.Add(box);
            box.TextChanged+=(_,_)=>{
                string hex=box.Text.Trim();
                bool ok=ProjectionProfile.IsColor(hex);
                if(ok){change(hex);chip.Background=BibleSlides.Paint(hex);}
                Invalid(key,ok?null:label+" · #RRGGBB");
            };
            Row(label,line);
        }
        void Family(string key,string label,string initial,Action<string> change)
        {
            var values=Fonts.SystemFontFamilies.Select(f=>f.Source).Append(initial).Distinct().Order().ToArray();
            Choice(key,label,values,Array.IndexOf(values,initial),i=>change(values[i]));
        }
        void ImageField(string label,string? current,Action<string?> change)
        {
            var line=new DockPanel();
            var clear=Button("×",()=>{change(null);Fields();Later();});clear.IsEnabled=current!=null;
            Right(line,clear);
            var pick=Button(current==null?T("Выбрать…","Вибрати…"):Path.GetFileName(current),()=>{
                var dialog=new OpenFileDialog{Filter="PNG, JPEG, BMP|*.png;*.jpg;*.jpeg;*.bmp"};
                if(dialog.ShowDialog(this)!=true)return;
                if(BibleSlides.Picture(dialog.FileName)==null){Message(T("Не удалось открыть изображение.","Не вдалося відкрити зображення."));return;}
                change(dialog.FileName);Fields();Later();
            });
            pick.ToolTip=current;line.Children.Add(pick);Row(label,line);
        }
        void Fields()
        {
            errors.Clear();section.IsEnabled=apply.IsEnabled=copy.IsEnabled=true;
            fields.Children.Clear();
            switch(section.SelectedIndex)
            {
                case 0:
                    Choice("ProjectionMode",T("Библия","Біблія"),["VisioBible",T("Нижние титры","Нижні титри")],
                        draft.LowerThird?1:0,i=>{
                            draft.LowerThird=i==1;
                            if(draft.LowerThird&&draft.Background=="#000000")draft.Background="#00B050";
                            else if(!draft.LowerThird&&draft.Background=="#00B050")draft.Background="#000000";
                            Fields();
                        });
                    Choice("ProjectionSongs",T("Песни","Пісні"),[T("Как в файле","Як у файлі"),T("Крупный текст","Великий текст"),T("Нижние титры","Нижні титри")],
                        draft.Songs=="large"?1:draft.Songs=="lower"?2:0,i=>draft.Songs=new[]{"original","large","lower"}[i]);
                    ColorField("ProjectionColor",T("Фон","Тло"),draft.Background,v=>draft.Background=v);
                    fields.Children.Add(Text(draft.LowerThird
                        ?T("Один перевод, номер и текст стиха. При скрытии остаётся сплошной фон.","Один переклад, номер і текст вірша. Після приховування залишається суцільне тло.")
                        :T("Изменения видны в предпросмотре. Сохраните вариант через ⋯ или примените к этому профилю.",
                           "Зміни видно в перегляді. Збережіть варіант через ⋯ або застосуйте до цього профілю."),true));
                    break;
                case 1:
                    Family("ProjectionFont",T("Шрифт Библии","Шрифт Біблії"),draft.Font,v=>draft.Font=v);
                    Family("ProjectionSongFont",T("Шрифт песен","Шрифт пісень"),draft.SongFont??draft.Font,v=>draft.SongFont=v);
                    if(draft.Songs=="original")fields.Children.Add(Text(T("В режиме «Как в файле» сохраняется шрифт презентации.","У режимі «Як у файлі» зберігається шрифт презентації."),true));
                    ColorField("ProjectionTextColor",T("Цвет текста","Колір тексту"),draft.Foreground,v=>draft.Foreground=v);
                    Toggle("ProjectionBold",T("Жирный шрифт","Жирний шрифт"),draft.Bold,v=>draft.Bold=v);
                    Toggle("ProjectionShadow",T("Тень","Тінь"),draft.Shadow,v=>draft.Shadow=v);
                    if(!draft.LowerThird)
                    {
                        Toggle("ProjectionAuto",T("Автоподбор размера стиха","Автодобір розміру вірша"),draft.AutoSize,v=>{draft.AutoSize=v;Fields();});
                        Number("ProjectionSize",draft.AutoSize?T("Минимум, пкс","Мінімум, пкс"):T("Размер, пкс","Розмір, пкс"),draft.Size,18,180,v=>draft.Size=v);
                        if(draft.AutoSize)Number("ProjectionMax",T("Максимум, пкс","Максимум, пкс"),draft.MaxSize,18,720,v=>draft.MaxSize=v);
                        Number("ProjectionVertical",T("Отступ по вертикали","Відступ по вертикалі"),draft.Vertical,40,260,v=>draft.Vertical=v);
                    }
                    else Number("ProjectionCaptionSize",T("Размер до, пкс","Розмір до, пкс"),draft.CaptionSize,20,160,v=>draft.CaptionSize=v);
                    Number("ProjectionSide",T("Боковые поля, пкс","Бічні поля, пкс"),draft.Side,12,320,v=>draft.Side=v);
                    Number("ProjectionSpacing",T("Интервал строк, %","Інтервал рядків, %"),draft.Spacing,90,180,v=>draft.Spacing=v);
                    Choice("ProjectionAlign",T("Выравнивание","Вирівнювання"),[T("Слева","Ліворуч"),T("По центру","По центру"),T("Справа","Праворуч")],
                        draft.Alignment=="Left"?0:draft.Alignment=="Right"?2:1,i=>draft.Alignment=new[]{"Left","Center","Right"}[i]);
                    Number("ProjectionStroke",T("Обводка, % · 0 выкл.","Обведення, % · 0 вимк."),draft.Stroke,0,15,v=>draft.Stroke=v);
                    ColorField("ProjectionStrokeColor",T("Цвет обводки","Колір обведення"),draft.StrokeColor,v=>draft.StrokeColor=v);
                    break;
                case 2:
                    ColorField("ProjectionColor",T("Основной цвет","Основний колір"),draft.Background,v=>draft.Background=v);
                    if(draft.LowerThird)
                    {
                        fields.Children.Add(Text(T("Для хромакея один и тот же цвет используется под титрами и после скрытия.",
                            "Для хромакею той самий колір використовується під титрами й після приховування."),true));
                        break;
                    }
                    Toggle("ProjectionGradient",T("Вертикальный градиент","Вертикальний градієнт"),draft.Gradient,v=>draft.Gradient=v);
                    ColorField("ProjectionGradientEnd",T("Нижний цвет","Нижній колір"),draft.GradientEnd,v=>draft.GradientEnd=v);
                    ImageField(T("Изображение поверх фона","Зображення поверх тла"),draft.BackgroundImage,v=>draft.BackgroundImage=v);
                    ColorField("ProjectionIdle",T("Цвет при скрытии","Колір після приховування"),draft.IdleColor,v=>draft.IdleColor=v);
                    ImageField(T("Фон при скрытии","Тло після приховування"),draft.IdleImage,v=>draft.IdleImage=v);
                    break;
                case 3:
                    if(draft.LowerThird)
                    {
                        fields.Children.Add(Text(T("В нижних титрах остаётся только номер перед стихом. Ссылка, полоски и изображение доступны в режиме VisioBible.",
                            "У нижніх титрах залишається тільки номер перед віршем. Посилання, смужки й зображення доступні в режимі VisioBible."),true));
                        break;
                    }
                    Toggle("ProjectionDecor",T("Декоративные полосы","Декоративні смуги"),draft.Decoration,v=>draft.Decoration=v);
                    Toggle("ProjectionCitation",T("Ссылка на стих","Посилання на вірш"),draft.Citation,v=>draft.Citation=v);
                    Family("ProjectionCitationFont",T("Шрифт ссылки","Шрифт посилання"),draft.CitationFont,v=>draft.CitationFont=v);
                    Number("ProjectionCitationSize",T("Размер ссылки","Розмір посилання"),draft.CitationSize,20,160,v=>draft.CitationSize=v);
                    ColorField("ProjectionCitationColor",T("Цвет ссылки","Колір посилання"),draft.CitationColor,v=>draft.CitationColor=v);
                    Toggle("ProjectionItalic",T("Курсив","Курсив"),draft.Italic,v=>draft.Italic=v);
                    Toggle("ProjectionUnderline",T("Подчёркивание","Підкреслення"),draft.Underline,v=>draft.Underline=v);
                    Toggle("ProjectionBook",T("Изображение Библии","Зображення Біблії"),draft.Book,v=>draft.Book=v);
                    ImageField(T("Своя картинка","Власне зображення"),draft.BookImage,v=>draft.BookImage=v);
                    Number("ProjectionBookWidth",T("Ширина картинки","Ширина зображення"),draft.BookWidth,100,420,v=>draft.BookWidth=v);
                    break;
                case 4:
                    Number("ProjectionBandHeight",T("Высота плашки, %","Висота плашки, %"),draft.BandHeight,12,45,v=>draft.BandHeight=v);
                    ColorField("ProjectionBandColor",T("Цвет плашки","Колір плашки"),draft.BandColor,v=>draft.BandColor=v);
                    Number("ProjectionOpacity",T("Непрозрачность, %","Непрозорість, %"),draft.BandOpacity,0,100,v=>draft.BandOpacity=v);
                    Number("ProjectionPadding",T("Отступ внутри, пкс","Відступ усередині, пкс"),draft.CaptionPadding,4,54,v=>draft.CaptionPadding=v);
                    Number("ProjectionCaptionSize",T("Размер до, пкс","Розмір до, пкс"),draft.CaptionSize,20,160,v=>draft.CaptionSize=v);
                    fields.Children.Add(Text(T("Для длинных строк шрифт уменьшается автоматически. Максимум две строки.",
                        "Для довгих рядків шрифт зменшується автоматично. Щонайбільше два рядки."),true));
                    break;
            }
        }
        Fields();Refresh();
    }
}
