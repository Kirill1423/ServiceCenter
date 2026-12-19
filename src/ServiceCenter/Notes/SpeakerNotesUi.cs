// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    readonly List<FrameworkElement> noteMarkers=new();
    TextBlock? noteText;
    ScrollViewer? noteViewport;
    Button? noteAction;
    Window? noteEditor;
    string NotesBackupRoot=>Path.Combine(store.DirectoryPath,"backups","notes");

    FrameworkElement NoteIcon(int size)=>new System.Windows.Shapes.Path{
        Data=Geometry.Parse("M2,1 L12,1 17,6 17,19 2,19 Z M12,1 L12,6 17,6 M5,9 H14 M5,12 H14 M5,15 H11"),
        Width=size,Height=size,Stretch=Stretch.Uniform,Stroke=accent,StrokeThickness=1.5,
        StrokeLineJoin=PenLineJoin.Round,VerticalAlignment=VerticalAlignment.Center};

    void ResetNotesView()
    {
        noteMarkers.Clear();noteViewport=null;noteText=null;noteAction=null;
    }
    void RefreshSpeakerNote()
    {
        if(presenterDocument?.Notes is not {} notes||noteText==null)return;
        noteText.Text=notes[previewSlide];
        noteViewport!.ScrollToTop();
        noteAction!.Content=notes.HasNote(previewSlide)?T("Изменить","Змінити"):T("Добавить","Додати");
    }
    FrameworkElement SpeakerNotesPane()
    {
        var dock=new DockPanel();
        var header=new DockPanel{Height=29};
        var icon=NoteIcon(16);icon.Margin=new Thickness(2,0,8,0);
        header.Children.Add(icon);
        noteAction=Button("",OpenNoteEditor);
        noteAction.Style=(Style)FindResource("TitleCommand");
        noteAction.Foreground=accent;
        noteAction.Padding=new Thickness(8,0,8,0);noteAction.Margin=new Thickness(0);
        noteAction.FontSize=13;noteAction.Tag="EditSpeakerNote";
        DockPanel.SetDock(noteAction,Dock.Right);header.Children.Add(noteAction);
        string caption=T("Заметки докладчика","Нотатки доповідача");
        header.Children.Add(new TextBlock{Text=caption,TextTrimming=TextTrimming.CharacterEllipsis,
            FontWeight=FontWeights.SemiBold,Foreground=muted,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
        DockPanel.SetDock(header,Dock.Top);
        dock.Children.Add(header);
        noteText=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=state.NotesFontSize,Foreground=fg,
            Margin=new Thickness(2,2,5,0),Tag="SpeakerNoteText"};
        noteViewport=new ScrollViewer{Content=noteText,Focusable=false,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        dock.Children.Add(noteViewport);
        var frame=new Border{Tag="SpeakerNotes",Height=state.NotesHeight,CornerRadius=new CornerRadius(8),
            Background=(Brush)FindResource("AppInput"),BorderBrush=(Brush)FindResource("AppBorder"),BorderThickness=new Thickness(1),
            Padding=new Thickness(10,4,6,8),Margin=new Thickness(3,6,3,6),Child=dock};
        AutomationProperties.SetName(frame,caption);
        RefreshSpeakerNote();
        return frame;
    }
    void OpenNotesFolder()
    {
        try
        {
            Directory.CreateDirectory(NotesBackupRoot);
            Process.Start(new ProcessStartInfo(NotesBackupRoot){UseShellExecute=true});
        }
        catch(Exception error){ReportError(T("Не удалось открыть копии","Не вдалося відкрити копії"),error);}
    }

    // An editor belongs to one slide even when the operator changes the live preview.
    void OpenNoteEditor()
    {
        if(presenterDocument?.Notes is not {} notes)return;
        var document=presenterDocument;
        int index=previewSlide;
        if(noteEditor!=null)
        {
            noteEditor.Close();
            if(noteEditor!=null){noteEditor.Activate();return;}
        }
        string title=T("Заметка докладчика","Нотатка доповідача")+" · "+T("слайд ","слайд ")+(index+1);
        var panel=new DockPanel{Margin=new Thickness(20)};
        var name=new TextBlock{Text=Path.GetFileName(document.SourcePath),ToolTip=document.SourcePath,
            Style=(Style)FindResource("SectionHeading"),TextTrimming=TextTrimming.CharacterEllipsis};
        DockPanel.SetDock(name,Dock.Top);panel.Children.Add(name);
        var input=new TextBox{Tag="NoteEditor",Text=notes[index].ReplaceLineEndings(),AcceptsReturn=true,
            TextWrapping=TextWrapping.Wrap,FontSize=state.NotesFontSize,MaxLength=SpeakerNotes.MaxLength,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        AutomationProperties.SetName(input,title);
        var dialog=AppDialogs.Create(this,title,panel,620,410);
        noteEditor=dialog;
        var footer=new StackPanel();
        var info=Text(notes.Legacy?
            T("PPT будет пересохранён в LibreOffice. Оформление может измениться. Перед заменой создаётся резервная копия.",
              "PPT буде збережено в LibreOffice. Оформлення може змінитися. Перед заміною створюється резервна копія."):
            T("Заметка сохранится в исходном файле. Перед заменой создаётся резервная копия.",
              "Нотатка збережеться у вихідному файлі. Перед заміною створюється резервна копія."),true);
        info.FontSize=13;info.Margin=new Thickness(3,10,3,6);
        footer.Children.Add(info);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=Button(T("Отмена","Скасувати"),dialog.Close);
        var save=Button(T("Сохранить","Зберегти"),()=>{});
        save.Style=(Style)FindResource("AccentButton");save.Tag="SaveSpeakerNote";
        save.ToolTip=state.SaveKey;
        row.Children.Add(cancel);row.Children.Add(save);footer.Children.Add(row);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);panel.Children.Add(input);
        bool saving=false,committed=false;
        string Value()=>input.Text.ReplaceLineEndings("\n");
        bool Dirty()=>Value()!=notes[index];
        save.IsEnabled=false;
        input.TextChanged+=(_,_)=>save.IsEnabled=!saving&&Dirty();
        async void Save()
        {
            if(saving||!Dirty())return;
            saving=true;save.IsEnabled=cancel.IsEnabled=false;input.IsReadOnly=true;
            try
            {
                info.Text=T("Проверяю файл и сохраняю заметку…","Перевіряю файл і зберігаю нотатку…");
                var backup=await notes.SaveAsync(index,Value(),NotesBackupRoot);
                committed=true;saving=false;
                dialog.Close();
                if(presenterDocument is {} current&&current.SourcePath.Equals(document.SourcePath,StringComparison.OrdinalIgnoreCase)
                   &&current.Slides.Count==notes.Count)
                {
                    current.Notes=notes;
                    if(index<noteMarkers.Count)noteMarkers[index].Visibility=notes.HasNote(index)?Visibility.Visible:Visibility.Collapsed;
                    if(previewSlide==index)RefreshSpeakerNote();
                }
                if(backup!=null)SchedulePreparation(document.SourcePath);
                if(backup!=null)
                    ShowNotice(NoticeLevel.Success,T("Заметка сохранена","Нотатку збережено"),
                        Path.GetFileName(document.SourcePath)+" · "+T("слайд ","слайд ")+(index+1),
                        actionLabel:T("Резервные копии","Резервні копії"),action:OpenNotesFolder);
            }
            catch(Exception error)
            {
                saving=false;save.IsEnabled=cancel.IsEnabled=true;input.IsReadOnly=false;
                info.Text=T("Не сохранено. Проверьте доступ к файлу.","Не збережено. Перевірте доступ до файлу.");
                AppDialogs.Error(dialog,info.Text,error,state.Language=="uk");
            }
        }
        save.Click+=(_,_)=>Save();
        dialog.PreviewKeyDown+=(_,e)=>{
            if(MatchesBinding(state.SaveKey,e)){e.Handled=true;Save();}
            else if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}
        };
        dialog.Closing+=(_,e)=>{
            if(saving){e.Cancel=true;return;}
            if(!committed&&Dirty())e.Cancel=!AppDialogs.Confirm(dialog,T("Закрыть без сохранения?","Закрити без збереження?"),
                T("Изменения заметки будут потеряны.","Зміни нотатки буде втрачено."),()=>{},state.Language=="uk");
        };
        dialog.Closed+=(_,_)=>noteEditor=null;
        dialog.Loaded+=(_,_)=>{input.Focus();input.CaretIndex=input.Text.Length;};
        dialog.Show();
    }

    Func<(int Font,int Height)> NoteSettings(StackPanel form)
    {
        form.Children.Add(new TextBlock{Text=T("Заметки докладчика","Нотатки доповідача"),
            Style=(Style)FindResource("SectionHeading"),Margin=new Thickness(3,16,3,4)});
        var row=new WrapPanel();
        ComboBox Setting(string label,string tag,int current,int[] values)
        {
            var options=values.Append(current).Distinct().Order().ToArray();
            var list=Options(options.Select(n=>n.ToString()).ToArray(),Array.IndexOf(options,current));
            list.Tag=tag;
            AutomationProperties.SetName(list,label);
            var field=new StackPanel{MinWidth=155,Margin=new Thickness(0,0,12,0)};
            field.Children.Add(Text(label));field.Children.Add(list);row.Children.Add(field);
            return list;
        }
        var font=Setting(T("Размер текста","Розмір тексту"),"NotesFontSize",state.NotesFontSize,[12,14,16,18,20,22,24,28,32,36]);
        var height=Setting(T("Высота блока","Висота блока"),"NotesHeight",state.NotesHeight,[88,104,128,160,192,240,280,320]);
        form.Children.Add(row);
        return ()=>(int.Parse((string)font.SelectedItem),int.Parse((string)height.SelectedItem));
    }
}
