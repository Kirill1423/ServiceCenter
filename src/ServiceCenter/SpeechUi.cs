using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using ServiceCenter.Speech;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Button? stopCapture;
    SpeechReceiver? speechReceiver;readonly DispatcherTimer speechTimer=new(){Interval=TimeSpan.FromMilliseconds(200)};
    TextBlock? speechText,speechStatus;TextBox? speechCode;Button? speechStart;long speechRevision=-1;bool speechStarting;int speechRequest;
    void InitSpeech(){speechTimer.Tick+=(_,_)=>RefreshSpeech();speechTimer.Start();Closed+=(_,_)=>speechTimer.Stop();}
    UIElement SpeechPane()
    {
        speechText=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=Math.Max(14,state.FontSize+1),Margin=new Thickness(3),Tag="SubtitleText"};
        speechText.Loaded+=(_,_)=>{speechRevision=-1;RefreshSpeech();};
        speechStatus=new TextBlock{Foreground=muted,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(3)};
        var heading=new DockPanel();var more=Button("⋯",()=>{Settings();SelectSettingsCategory("speech");});more.ToolTip=T("Настройки субтитров","Налаштування субтитрів");DockPanel.SetDock(more,Dock.Right);heading.Children.Add(more);heading.Children.Add(Text(T("Субтитры оператора","Субтитри оператора")));
        stopCapture=Button(T("Остановить микрофон","Зупинити мікрофон"),()=>ServiceButton(Computers.ServiceAction.StopSpeech));
        stopCapture.Tag="StopCaptionCapture";
        var panel=new StackPanel{Children={heading,stopCapture,speechStatus,CreateHintButton(),new ScrollViewer{Content=speechText,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled}}};speechRevision=-1;RefreshSpeech();
        return new Border{BorderBrush=bg,BorderThickness=new Thickness(0,1,0,0),MinHeight=100,Child=panel};
    }
    void RefreshSpeech()
    {
        if(stopCapture!=null)
        {
            bool capturing=computerPair?.Primary==true?peerServices?.Capturing==true:managedSpeech;
            stopCapture.Visibility=capturing?Visibility.Visible:Visibility.Collapsed;
        }
        var snapshot=computerCaption??speechReceiver?.Buffer.Snapshot()??new SubtitleSnapshot("","stopped",0,default);
        if(speechStatus!=null)speechStatus.Text=snapshot.State switch{"waiting"=>T("Ожидание второго компьютера · только оператору","Очікування другого комп’ютера · лише оператору"),"connected"=>T("Подключено · только оператору","Підключено · лише оператору"),"paused"=>T("Распознавание приостановлено","Розпізнавання призупинено"),_=>T("Распознавание остановлено. Только оператору.","Розпізнавання зупинено. Лише оператору.")};
        if(suggestion!=null&&Environment.TickCount64-hintAt>=30000)ResetHints();
        string? translation=state.VerseSuggestions?state.BiblePrimary:null;
        bool changed=translation!=hintTranslation||snapshot.State!=hintState;
        if(changed)ResetHints();
        if(speechText==null||!changed&&speechRevision==snapshot.Revision&&hintText==snapshot.Text)return;
        bool update=changed||hintText!=snapshot.Text||processedSpeechRevision!=snapshot.Revision;
        processedSpeechRevision=snapshot.Revision;
        hintText=snapshot.Text;hintState=snapshot.State;hintTranslation=translation;
        speechRevision=snapshot.Revision;speechText.Inlines.Clear();
        if(update)SuggestVerse(snapshot.State=="connected"?snapshot.Text:"");
        int offset=0;foreach(Match number in Regex.Matches(snapshot.Text,@"\p{Nd}+(?:[.,:–-]\p{Nd}+)*")){if(number.Index>offset)speechText.Inlines.Add(new Run(snapshot.Text[offset..number.Index]));speechText.Inlines.Add(new Run(number.Value){FontWeight=FontWeights.Bold});offset=number.Index+number.Length;}if(offset<snapshot.Text.Length)speechText.Inlines.Add(new Run(snapshot.Text[offset..]));
    }
    async Task StopSpeech()
    {
        await StopLocalPipe();speechRequest++;var previous=speechReceiver;speechReceiver=null;speechRevision=-1;if(speechCode!=null)speechCode.Clear();if(previous!=null)await previous.DisposeAsync();RefreshSpeech();if(speechStart!=null)speechStart.IsEnabled=!speechStarting;
    }
    async void StartSpeech(string address,string port)
    {
        if(speechStarting)return;speechStarting=true;if(speechStart!=null)speechStart.IsEnabled=false;
        try
        {
            if(!IPAddress.TryParse(address,out var ip)||!SpeechPairing.LocalAddress(ip)||!int.TryParse(port,out int number)||number<1024||number>65535)throw new ArgumentException(T("Выберите локальный адрес и порт 1024–65535.","Оберіть локальну адресу та порт 1024–65535."));
            await StopSpeech();int request=++speechRequest;if(speechStart!=null)speechStart.IsEnabled=false;var receiver=await Task.Run(()=>new SpeechReceiver(ip,number));
            if(closingWindow||request!=speechRequest){await receiver.DisposeAsync();return;}speechReceiver=receiver;state.SpeechAddress=ip.ToString();state.SpeechPort=number;if(speechCode!=null)speechCode.Text=receiver.Pairing.Encode();Persist();RefreshSpeech();
        }
        catch(Exception error){ReportError(T("Не удалось включить субтитры","Не вдалося увімкнути субтитри"),error);if(speechStart!=null)speechStart.IsEnabled=true;}
        finally{speechStarting=false;if(speechStart!=null)speechStart.IsEnabled=speechReceiver==null;}
    }
    void SpeechSettings(StackPanel form)
    {
        form.Children.Add(Button(T("Модели и распознавание речи","Моделі й розпізнавання мовлення"),()=>SelectSettingsCategory("components")));
        if(ComputerMode){LinkShortcut(form);return;}
        form.Children.Add(Text(T("Приём с компьютера распознавания","Приймання з комп’ютера розпізнавання")));
        form.Children.Add(Text(T("На втором компьютере запустите «Распознавание речи». Звук обрабатывается там; сюда поступает только текст.","На другому комп’ютері запустіть «Розпізнавання мовлення». Звук обробляється там; сюди надходить лише текст."),true));
        var addresses=new List<string>{"127.0.0.1"};foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up))foreach(var value in adapter.GetIPProperties().UnicastAddresses)if(value.Address.AddressFamily==AddressFamily.InterNetwork&&SpeechPairing.LocalAddress(value.Address)&&!addresses.Contains(value.Address.ToString()))addresses.Add(value.Address.ToString());
        if(addresses.Contains(state.SpeechAddress)==false)addresses.Add(state.SpeechAddress);
        var address=new ComboBox{ItemsSource=addresses,SelectedItem=state.SpeechAddress,Margin=new Thickness(3)};var port=new TextBox{Text=state.SpeechPort.ToString(),Margin=new Thickness(3)};
        form.Children.Add(Text(T("Адрес этого компьютера: для второго ПК выберите адрес локальной сети, не 127.0.0.1","Адреса цього комп’ютера: для другого ПК оберіть адресу локальної мережі, не 127.0.0.1")));form.Children.Add(address);form.Children.Add(Text(T("Порт","Порт")));form.Children.Add(port);
        var controls=new WrapPanel();speechStart=Button(T("Включить приём","Увімкнути приймання"),()=>StartSpeech((string?)address.SelectedItem??"",port.Text));speechStart.Style=(Style)FindResource("AccentButton");speechStart.IsEnabled=speechReceiver==null&&!speechStarting;controls.Children.Add(speechStart);controls.Children.Add(Button(T("Остановить","Зупинити"),async()=>await StopSpeech()));form.Children.Add(controls);
        form.Children.Add(Text(T("Код подключения для второго компьютера","Код підключення для другого комп’ютера")));speechCode=new TextBox{IsReadOnly=true,Text=speechReceiver?.Pairing.Encode()??"",MaxHeight=100,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(3)};form.Children.Add(speechCode);
        form.Children.Add(Button(T("Копировать код","Копіювати код"),()=>{if(speechReceiver!=null)try{Clipboard.SetText(speechReceiver.Pairing.Encode());}catch(Exception e){ReportError(T("Не удалось скопировать код","Не вдалося скопіювати код"),e);}}));
        form.Children.Add(Text(T("Код действует до остановки приёма. Передайте его программе на втором ПК. При закрытии программы приём выключается; текст и звук не сохраняются.","Код діє до зупинки приймання. Передайте його програмі на другому ПК. Після закриття програми приймання вимикається; текст і звук не зберігаються."),true));
    }
}
