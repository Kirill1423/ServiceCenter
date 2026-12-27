using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    string settingsCategory="general";
    StackPanel? settingsRoot,settingsBody;
    readonly Dictionary<string,StackPanel> settingsForms=new();
    readonly Dictionary<string,Button> settingsNavigation=new();

    void OpenSettingsCenter()
    {
        settingsCategory=state.SettingsCategory;
        searchCancellation?.Cancel();CloseSearch();settingsForms.Clear();settingsNavigation.Clear();
        settingsRoot=new StackPanel{Margin=new Thickness(16),Tag="Settings"};
        settingsRoot.Children.Add(new TextBlock{Text=T("Настройки","Налаштування"),Style=(Style)FindResource("SettingsHeading")});
        var tabs=new WrapPanel{Margin=new Thickness(0,8,0,16)};
        foreach(var section in new[]{("general",T("Общие","Загальні")),("computers",T("Компьютеры","Комп’ютери")),("components",T("Компоненты","Компоненти")),("output",T("Экран вывода","Екран виведення")),("projection",T("Оформление","Оформлення")),("templates",T("Шаблоны песен","Шаблони пісень")),("bible",T("Библия","Біблія")),("music",T("Музыка","Музика")),("cache",T("Кеш презентаций","Кеш презентацій")),("folders",T("Папки презентаций","Папки презентацій")),("maintenance",T("Обслуживание библиотеки","Обслуговування бібліотеки")),("telegram","Telegram"),("speech",T("Субтитры","Субтитри")),("assistant",T("ИИ-помощник","ШІ-помічник")),("comparison",T("Сравнение песен","Порівняння пісень")),("keys",T("Горячие клавиши","Гарячі клавіші")),("diagnostics",T("Диагностика","Діагностика")),("updates",T("Обновления","Оновлення"))})
        {
            string key=section.Item1;var button=Button(section.Item2,()=>SelectSettingsCategory(key));button.Tag="SettingsCategory:"+key;
            button.ToolTip=section.Item2;
            string icon=key switch{"updates" or "diagnostics"=>"lucide-circle-check","general"=>"fluent-settings","components" or "projection" or "templates" or "maintenance"=>"lucide-layers","output" or "computers"=>"lucide-monitor","bible"=>"fluent-book","music"=>"fluent-speaker_2","folders"=>"fluent-folder","telegram" or "assistant"=>"fluent-chat","speech"=>"fluent-speaker_2","comparison"=>"lucide-layers",_=>"lucide-keyboard"};
            var caption=new StackPanel{Orientation=Orientation.Horizontal};caption.Children.Add(DesignIcon(icon));caption.Children.Add(new TextBlock{Text=section.Item2,VerticalAlignment=VerticalAlignment.Center});button.Content=caption;
            System.Windows.Automation.AutomationProperties.SetName(button,section.Item2);
            settingsNavigation[key]=button;tabs.Children.Add(button);
        }
        settingsRoot.Children.Add(tabs);settingsBody=new StackPanel();settingsRoot.Children.Add(settingsBody);
        center.Content=settingsRoot;HighlightWorkspaceTab("settings");SelectSettingsCategory(settingsNavigation.ContainsKey(settingsCategory)?settingsCategory:"general");
    }
    void SelectSettingsCategory(string key)
    {
        if(settingsBody==null||!settingsNavigation.ContainsKey(key))return;
        settingsCategory=key;
        state.SettingsCategory=key;Schedule();
        if(!settingsForms.TryGetValue(key,out var form))
        {
            form=new StackPanel();
            switch(key)
            {
                case "general":GeneralSettings(form);break;
                case "computers":ComputerSettings(form);break;
                case "components":ComponentSettings(form);break;
                case "output":OutputSettings(form);break;
                case "projection":ProjectionSettings(form);break;
                case "templates":TemplateSettings(form);break;
                case "bible":BibleSettings(form);break;
                case "music":MusicSettings(form);break;
                case "cache":CacheSettings(form);break;
                case "folders":FolderSettings(form);break;
                case "maintenance":MaintenanceSettings(form);break;
                case "telegram":TelegramSettings(form);break;
                case "speech":SpeechSettings(form);break;
                case "assistant":AssistantSettings(form);break;
                case "diagnostics":DiagnosticsSettings(form);break;
                case "updates":UpdateSettings(form);break;
                case "comparison":ComparisonSettings(form);break;
                case "keys":ShortcutSettings(form);OutputShortcutSettings(form);break;
            }
            settingsForms[key]=form;
        }
        settingsBody.Children.Clear();
        Detach(form);
        var component=key switch{"computers"=>"SINAI Link","templates"=>"SINAI Studio","speech"=>"SINAI Speech","assistant"=>"J.A.R.V.I.S.",_=>""};
        var heading=new TextBlock{Text=(string)settingsNavigation[key].ToolTip+(component.Length==0?"":" · "+component),Style=(Style)FindResource("SectionHeading")};
        var content=new StackPanel();content.Children.Add(heading);content.Children.Add(form);
        settingsBody.Children.Add(new Border{Style=(Style)FindResource("SettingsCard"),Child=content});
        UiMotion.FadeIn(settingsBody);
        foreach(var entry in settingsNavigation)entry.Value.Style=(Style)FindResource(entry.Key==key?"AccentButton":typeof(Button));
        workScroll.ScrollToTop();
    }
    void GeneralSettings(StackPanel form)
    {
        AddComputerSetup(form);
        var language=Options(new[]{"Русский","Українська"},state.Language=="ru"?0:1);
        var font=Options(new[]{"12","14","16","18","20","22"},Array.IndexOf(new[]{12d,14,16,18,20,22},state.FontSize));
        var startup=new CheckBox{Content=T("Запускать вместе с Windows","Запускати разом із Windows"),IsChecked=state.AutoStart};
        form.Children.Add(Text(T("Язык интерфейса","Мова інтерфейсу")));form.Children.Add(language);
        form.Children.Add(Text(T("Размер текста и элементов","Розмір тексту й елементів")));form.Children.Add(font);form.Children.Add(startup);
        var readNotes=NoteSettings(form);
        var saveMotion=MotionSettings(form);
        var apply=Button(T("Применить","Застосувати"),()=>
        {
            try
            {
                bool auto=startup.IsChecked==true;
                if(auto!=state.AutoStart){using var run=Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");if(auto)run.SetValue("ServiceCenter","\""+Environment.ProcessPath+"\"");else run.DeleteValue("ServiceCenter",false);}
                CaptureLayout();state.AutoStart=auto;state.Language=language.SelectedIndex==0?"ru":"uk";state.FontSize=double.Parse((string)font.SelectedItem);
                (state.NotesFontSize,state.NotesHeight)=readNotes();saveMotion();
                AddHistory(T("Настройки изменены","Налаштування змінено"));Build();Title=BuildInfo.WindowTitle(state.Language);Settings();if(TryPersist())ShowNotice(NoticeLevel.Success,T("Настройки сохранены","Налаштування збережено"));
            }catch(Exception error){ReportError(T("Не удалось применить настройки","Не вдалося застосувати налаштування"),error);}
        });apply.Tag="ApplyGeneralSettings";apply.Style=(Style)FindResource("AccentButton");form.Children.Add(apply);
        form.Children.Add(Button(T("Резервные копии заметок","Резервні копії нотаток"),OpenNotesFolder));
        form.Children.Add(Button(T("Сбросить раскладку текущего режима","Скинути розкладку поточного режиму"),()=>{state.Layouts[mode]=new Layout();Build();Settings();Persist();}));
    }
    void ShortcutSettings(StackPanel form)
    {
        var fields=new[]{(T("Сохранить","Зберегти"),state.SaveKey),(T("Настройки","Налаштування"),state.SettingsKey),(T("История","Історія"),state.HistoryKey),(T("Открыть","Відкрити"),state.OpenKey),(T("В очередь","До черги"),state.QueueAddKey),(T("Вверх","Вгору"),state.QueueUpKey),(T("Вниз","Вниз"),state.QueueDownKey)};
        var inputs=fields.Select(item=>new TextBox{Text=item.Item2,Tag="Shortcut:"+item.Item1}).ToArray();
        for(int i=0;i<fields.Length;i++){form.Children.Add(Text(fields[i].Item1));form.Children.Add(inputs[i]);}
        form.Children.Add(Button(T("Применить","Застосувати"),()=>
        {
            try
            {
                string[] values=inputs.Select(t=>t.Text.Trim()).ToArray();ValidateBindings(("save",values[0]),("settings",values[1]),("history",values[2]),("open",values[3]),("queueAdd",values[4]),("queueUp",values[5]),("queueDown",values[6]));
                state.SaveKey=values[0];state.SettingsKey=values[1];state.HistoryKey=values[2];state.OpenKey=values[3];state.QueueAddKey=values[4];state.QueueUpKey=values[5];state.QueueDownKey=values[6];if(TryPersist())ShowNotice(NoticeLevel.Success,T("Клавиши сохранены","Клавіші збережено"));
            }catch(Exception error){ReportError(T("Не удалось применить настройки","Не вдалося застосувати налаштування"),error);}
        }));
    }
}
