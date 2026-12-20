// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using NAudio.CoreAudioApi;
using ServiceCenter.Computers;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    internal sealed record CaptionDevice(string Id,string Label,int Channels)
    {
        public override string ToString()=>Label;
    }
    internal Func<IEnumerable<CaptionDevice>> CaptionDevices {get;init;}=ListInputs;
    static IEnumerable<CaptionDevice> ListInputs()
    {
        var result=new List<CaptionDevice>();
        try
        {
            using var devices=new MMDeviceEnumerator();
            foreach(var device in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active))
            {
                using(device)
                try
                {
                    using var client=device.AudioClient;
                    result.Add(new(device.ID,device.FriendlyName,client.MixFormat.Channels));
                }
                catch(System.Runtime.InteropServices.COMException){}
            }
        }
        catch(Exception){}
        return result;
    }
    Func<bool> CaptionSettings(StackPanel form,ComputerPair pair,CheckBox transfer)
    {
        var body=new StackPanel{Margin=new Thickness(4,4,4,8)};
        form.Children.Add(body);
        var pick=new ComboBox{Tag="CaptionDevice",Margin=new Thickness(3),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var channel=new ComboBox{Tag="CaptionChannel",Margin=new Thickness(3)};
        var model=new ComboBox{Tag="CaptionModel",Margin=new Thickness(3),ItemsSource=new[]{"Whisper Tiny","Whisper Base","Whisper Small"},
            SelectedIndex=state.CaptionModel switch{"base"=>1,"small"=>2,_=>0}};
        var remote=new CheckBox{Tag="AllowRemoteMic",IsChecked=pair.RemoteMic,Margin=new Thickness(4,6,4,4),
            Content=Text(T("Разрешить запуск микрофона с основного ПК","Дозволити запуск мікрофона з основного ПК"))};
        void Channels()
        {
            var input=pick.SelectedItem as CaptionDevice;
            var choices=new List<string>{T("Смешать каналы","Змішати канали")};
            for(int i=1;i<=(input?.Channels??0);i++)choices.Add(T("Канал ","Канал ")+i);
            channel.ItemsSource=choices;
            channel.SelectedIndex=input?.Id==state.CaptionInput?Math.Clamp(state.CaptionChannel,0,choices.Count-1):0;
            channel.IsEnabled=choices.Count>1;
            remote.IsEnabled=input?.Id.Length>0;
        }
        void Scan()
        {
            var current=(pick.SelectedItem as CaptionDevice)?.Id??state.CaptionInput;
            var inputs=CaptionDevices().ToList();
            inputs.Insert(0,new("",inputs.Count==0?T("Нет доступных входов","Немає доступних входів"):
                T("Выберите аудиовход","Виберіть аудіовхід"),0));
            pick.ItemsSource=inputs;pick.SelectedItem=inputs.FirstOrDefault(x=>x.Id==current)??inputs[0];
            Channels();
        }
        pick.SelectionChanged+=(_,_)=>Channels();
        var line=new DockPanel();
        var scan=Button(T("Обновить","Оновити"),Scan);scan.Tag="RefreshInputs";DockPanel.SetDock(scan,Dock.Right);
        line.Children.Add(scan);line.Children.Add(pick);body.Children.Add(line);
        var row=new Grid();
        row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new());
        Grid.SetColumn(model,1);row.Children.Add(channel);row.Children.Add(model);body.Children.Add(row);
        body.Children.Add(remote);
        body.Children.Add(Text(T("Выберите установленную модель. Аудио остаётся на этом ПК. При разрыве связи дистанционно запущенный микрофон выключится.",
            "Виберіть установлену модель. Звук залишається на цьому ПК. У разі розриву зв’язку дистанційно запущений мікрофон вимкнеться."),true));
        void Toggle()
        {
            body.Visibility=transfer.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
            if(transfer.IsChecked==true&&pick.ItemsSource==null)Scan();
        }
        transfer.Click+=(_,_)=>Toggle();Toggle();
        return ()=>{
            if(transfer.IsChecked!=true)return false;
            state.CaptionInput=(pick.SelectedItem as CaptionDevice)?.Id??"";
            state.CaptionChannel=Math.Max(0,channel.SelectedIndex);
            state.CaptionModel=model.SelectedIndex switch{1=>"base",2=>"small",_=>"tiny"};
            return remote.IsChecked==true&&state.CaptionInput.Length>0;
        };
    }
    Action AddServiceControls(StackPanel form,ComputerPair pair)
    {
        var title=Text(T("Управление на втором ПК","Керування на другому ПК"));
        title.FontWeight=FontWeights.SemiBold;form.Children.Add(title);
        var note=Text("",true);note.Tag="ServiceMessage";
        Button ActionButton(ServiceAction action,string label)
        {
            var b=Button(label,()=>ServiceButton(action));
            b.Tag="Service:"+action;
            return b;
        }
        var load=ActionButton(ServiceAction.LoadModel,T("Запустить","Запустити"));
        var unload=ActionButton(ServiceAction.UnloadModel,T("Остановить","Зупинити"));
        var start=ActionButton(ServiceAction.StartSpeech,T("Начать","Почати"));
        var stop=ActionButton(ServiceAction.StopSpeech,T("Остановить","Зупинити"));
        TextBlock Line(string key,Button first,Button second)
        {
            var panel=new DockPanel{Margin=new Thickness(2,2,2,3)};
            DockPanel.SetDock(second,Dock.Right);panel.Children.Add(second);
            DockPanel.SetDock(first,Dock.Right);panel.Children.Add(first);
            var status=Text("");status.Tag=key;status.VerticalAlignment=VerticalAlignment.Center;
            panel.Children.Add(status);form.Children.Add(panel);
            return status;
        }
        var model=Line("ModelPower",load,unload);
        var speech=Line("SpeechPower",start,stop);
        form.Children.Add(note);
        return ()=>{
            var value=pair.Primary?peerServices:ServiceSnapshot();
            bool ready=value!=null&&pendingOrder==null&&(!pair.Primary||computerOnline);
            bool ai=pair.Model&&value?.Model==true;
            bool voice=value?.Captions==true;
            bool live=value?.Capturing==true;
            bool separate=!live&&(computerCaption??speechReceiver?.Buffer.Snapshot())?.State is "connected" or "paused";
            load.IsEnabled=ready&&ai&&!value!.ModelBusy&&!value.Loaded;
            unload.IsEnabled=ready&&ai&&!value!.ModelBusy&&value.Loaded;
            start.IsEnabled=ready&&voice&&!live&&!separate&&!value!.SpeechBusy&&value.Device&&(!pair.Primary||value.RemoteMic);
            stop.IsEnabled=ready&&voice&&live&&!value!.SpeechBusy;
            model.Text=T("Джарвис · ","Джарвіс · ")+(value==null?"—":!ai?T("отключён","вимкнено"):
                value.ModelBusy?T("подождите…","зачекайте…"):value.Loaded?T("в памяти","у пам’яті"):T("не загружен","не завантажено"));
            speech.Text=T("Микрофон · ","Мікрофон · ")+(value==null?"—":value.SpeechBusy?T("подождите…","зачекайте…"):
                separate?T("отдельное окно","окреме вікно"):live?T("включён","увімкнено"):T("выключен","вимкнено"));
            model.Foreground=value?.Loaded==true?accent:fg;speech.Foreground=live?accent:fg;
            note.Text=value==null?(computerOnline?T("Для управления обновите оба ПК.","Для керування оновіть обидва ПК."):T("Нет связи","Немає зв’язку")):
                pendingOrder!=null?T("Отправляем команду…","Надсилаємо команду…"):value.Issue switch{
                    ServiceIssue.Busy=>T("Другая операция ещё выполняется.","Інша операція ще виконується."),
                    ServiceIssue.Model=>T("Проверьте Ollama и выбранную модель на втором ПК.","Перевірте Ollama й вибрану модель на другому ПК."),
                    ServiceIssue.Permission=>T("Проверьте разрешения на втором ПК.","Перевірте дозволи на другому ПК."),
                    ServiceIssue.MissingPackage=>T("Установите модуль распознавания 0.31.5 и выбранную модель на втором ПК.","Установіть модуль розпізнавання 0.31.5 і вибрану модель на другому ПК."),
                    ServiceIssue.Speech=>T("Проверьте вход и доступ к микрофону на втором ПК.","Перевірте вхід і доступ до мікрофона на другому ПК."),
                    ServiceIssue.SeparateWindow=>T("Закройте отдельное окно распознавания.","Закрийте окреме вікно розпізнавання."),
                    _ when voice&&!value.Device=>T("Выберите аудиовход на втором ПК и примените настройки.","Виберіть аудіовхід на другому ПК й застосуйте налаштування."),
                    _ when voice&&pair.Primary&&!value.RemoteMic=>T("Запуск микрофона разрешён только на втором ПК.","Запуск мікрофона дозволено лише на другому ПК."),
                    _=>""
                };
            note.Visibility=note.Text==""?Visibility.Collapsed:Visibility.Visible;
        };
    }
}
