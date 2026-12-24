// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    void TemplateSettings(StackPanel form)
    {
        var kind=Options([T("Зал","Зала"),"Хромакей"],0);kind.Tag="TemplateKind";
        var selected=new ComboBox{Tag="TemplateChoice",Margin=new Thickness(3)};
        form.Children.Add(SongColumns(kind,selected));
        var fields=new StackPanel();form.Children.Add(fields);
        void List()
        {
            bool key=kind.SelectedIndex==1;
            var available=state.SongTemplates.Where(s=>s.Key==key).ToList();
            selected.ItemsSource=available;selected.SelectedItem=available.First(s=>s.Id==(key?state.KeyTemplate:state.HallTemplate));
        }
        void Display()
        {
            fields.Children.Clear();
            if(selected.SelectedItem is not SongTemplate basis)return;
            var entry=basis;
            var editor=new StackPanel();fields.Children.Add(editor);
            var preview=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var notice=Text("",true);
            TextBox Field(string label,string key,string value)
            {
                var input=new TextBox{Text=value,Tag=key,Margin=new Thickness(3),MaxLength=100};
                editor.Children.Add(SongColumns(Text(label,true),input));return input;
            }
            var name=Field(T("Имя шаблона","Назва шаблону"),"TemplateName",basis.Name);
            var lines=Field(T("Строк на слайде","Рядків на слайді")+(basis.Key?" · 1–2":" · 1–12"),"TemplateLines",basis.Lines.ToString());
            var image=new WrapPanel();
            var sampleName=Text("",true);
            var page=Field(T("Номер слайда образца","Номер слайда зразка"),"TemplatePage",basis.Page.ToString());
            editor.Children.Add(image);editor.Children.Add(sampleName);
            var font=SongFontPicker("TemplateFont","Шрифт");
            editor.Children.Add(SongColumns(Text("Шрифт",true),font));
            font.SelectionChanged+=(_,_)=>preview.Content=null;
            var size=Field(T("Размер, пт · 10–180","Розмір, пт · 10–180"),"TemplateSize",basis.Points.ToString());
            var background=Field(T("Фон · #RRGGBB","Тло · #RRGGBB"),"TemplateBackground",basis.Background);
            var foreground=Field(T("Текст · #RRGGBB","Текст · #RRGGBB"),"TemplateTextColor",basis.Foreground);
            var band=Field(T("Высота плашки, % · 12–45","Висота плашки, % · 12–45"),"TemplateBand",basis.Band.ToString());
            var opacity=Field(T("Непрозрачность, %","Непрозорість, %"),"TemplateOpacity",basis.Opacity.ToString());
            void Refresh()
            {
                bool custom=entry.Sample!=null;
                ((FrameworkElement)page.Parent).Visibility=custom?Visibility.Visible:Visibility.Collapsed;
                LoadSongFonts(font,entry);
                foreach(var box in new[]{size,background,foreground,band,opacity})
                    ((FrameworkElement)box.Parent).Visibility=custom||(!entry.Key&&(box==band||box==opacity))?Visibility.Collapsed:Visibility.Visible;
                sampleName.Text=custom?Path.GetFileName(entry.Sample):T("Встроенный шаблон","Вбудований шаблон");
                sampleName.ToolTip=entry.Sample;preview.Content=null;
            }
            image.Children.Add(Button(T("Выбрать образец PPTX…","Вибрати зразок PPTX…"),()=>{
                var dialog=new OpenFileDialog{Filter="PowerPoint|*.pptx"};
                if(dialog.ShowDialog(this)!=true)return;
                entry=entry with{Sample=dialog.FileName,OverrideSampleFont=false};page.Text="1";
                string stem=Path.GetFileNameWithoutExtension(dialog.FileName);
                name.Text=stem;
                for(int i=2;state.SongTemplates.Any(t=>t.Key==entry.Key&&t.Name.Equals(name.Text,StringComparison.OrdinalIgnoreCase));i++)
                    name.Text=stem+" ("+i+")";
                Refresh();
            }));
            image.Children.Add(Button(T("Встроенный","Вбудований"),()=>{entry=entry with{Sample=null};page.Text="1";Refresh();}));
            Refresh();
            SongTemplate Read()
            {
                int Number(TextBox box,int min,int max)=>int.TryParse(box.Text,out int n)&&n>=min&&n<=max?n:
                    throw new InvalidDataException(T("Допустимое значение · ","Допустиме значення · ")+min+"–"+max);
                string Color(string text)=>ProjectionProfile.IsColor(text)?text:throw new InvalidDataException("#RRGGBB");
                var result=entry with{Name=name.Text.Trim(),Lines=Number(lines,1,entry.Key?2:12),Page=Number(page,1,500)};
                if(result.Name=="")throw new InvalidDataException(T("Введите имя шаблона.","Введіть назву шаблону."));
                result=WithSongFont(result,font);
                if(entry.Sample!=null)return result;

                return result with{Points=Number(size,10,180),Background=Color(background.Text),Foreground=Color(foreground.Text),
                    Band=Number(band,12,45),Opacity=Number(opacity,0,100)};
            }
            async Task Run(bool save)
            {
                try
                {
                    var style=Read();
                    form.IsEnabled=false;notice.Text=T("Подготовка…","Підготовка…");preview.Content=null;
                    var token=preparationLifetime.Token;
                    if(!save)
                    {
                        await PreviewGeneratedSong(preview,new("Sample",null,"Співає вся земля\nІ небо славить Бога\nУ світлі нового дня\nНас кличе знов дорога"),style,token);
                        notice.Text="";preview.BringIntoView();return;
                    }
                    bool copy=!style.Name.Equals(basis.Name,StringComparison.OrdinalIgnoreCase);
                    if(copy&&state.SongTemplates.Any(s=>s.Key==style.Key&&s.Name.Equals(style.Name,StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException(T("Это имя уже занято.","Ця назва вже зайнята."));
                    if(copy)style=style with{Id=Guid.NewGuid()};
                    if(style.Sample!=null&&style.Sample!=basis.Sample)
                    {
                        var source=style.Sample;
                        var folder=Path.Combine(store.DirectoryPath,"song-templates",Guid.NewGuid().ToString("N"));
                        var path=Path.Combine(folder,Path.GetFileName(source));
                        await Task.Run(()=>{
                            using var check=new SongDeck(style);
                            Directory.CreateDirectory(folder);
                            File.Copy(source,path);
                        },token);
                        style=style with{Sample=path};
                    }
                    else await Task.Run(()=>{using var check=new SongDeck(style);},token);
                    if(closingWindow)return;
                    var previous=state.SongTemplates;
                    var hall=state.HallTemplate;var key=state.KeyTemplate;
                    state.SongTemplates=previous.Where(s=>s.Id!=style.Id).Append(style).ToList();
                    if(style.Key)state.KeyTemplate=style.Id;else state.HallTemplate=style.Id;
                    SongTemplate.Init(state);
                    if(!TryPersist()){state.SongTemplates=previous;state.HallTemplate=hall;state.KeyTemplate=key;return;}
                    List();ShowNotice(NoticeLevel.Success,T("Шаблон по умолчанию","Шаблон за замовчуванням"),style.Name);
                }
                catch(OperationCanceledException)when(closingWindow){}
                catch(Exception ex){notice.Text=ex.Message;}
                finally{form.IsEnabled=true;}
            }
            var actions=new WrapPanel();
            var save=Button(T("Сохранить и выбрать","Зберегти й вибрати"),()=>_=Run(true));save.Tag="TemplateSave";
            save.Style=(Style)FindResource("AccentButton");actions.Children.Add(save);
            actions.Children.Add(Button(T("Предпросмотр","Перегляд"),()=>_=Run(false)));
            var remove=Button(T("Удалить","Видалити"),()=>{
                AppDialogs.Confirm(this,T("Удалить шаблон?","Видалити шаблон?"),basis.Name,()=>{
                    state.SongTemplates.Remove(basis);SongTemplate.Init(state);Persist();List();
                },state.Language=="uk");
            });
            remove.IsEnabled=state.SongTemplates.Count(s=>s.Key==basis.Key)>1;actions.Children.Add(remove);
            fields.Children.Add(Text(T("Для нового варианта измените имя. В образце используется самый большой по объёму текста блок или поле {{text}}.",
                "Для нового варіанта змініть назву. У зразку використовується блок з найдовшим текстом або поле {{text}}."),true));
            fields.Children.Add(actions);fields.Children.Add(notice);fields.Children.Add(preview);
        }
        kind.SelectionChanged+=(_,_)=>List();selected.SelectionChanged+=(_,_)=>Display();List();
    }
}
