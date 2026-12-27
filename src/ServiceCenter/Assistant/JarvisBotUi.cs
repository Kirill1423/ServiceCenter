// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    string BotFile=>Path.Combine(store.DirectoryPath,"jarvis-bot.dpapi");
    JarvisBotAccess? botAccess;
    JarvisBotSession? phoneBot;
    bool botBusy,botRead;
    string botNote="";
    Action? refreshBotPanel;
    internal Func<string,JarvisBotApi> BotConnection=token=>new(token);
    void StopPhoneBot()
    {
        if(phoneBot!=null){phoneBot.Stop();phoneBot=null;botNote="";}
        refreshBotPanel?.Invoke();
    }
    string BotError(Exception e)=>e switch
    {
        BotFailure{Status:401 or 404}=>T("Токен не принят. Скопируйте его целиком из BotFather.","Токен не прийнято. Скопіюйте його повністю з BotFather."),
        BotFailure{Status:409}=>T("Бот занят другим подключением. Проверьте другой ПК или webhook.","Бот зайнятий іншим підключенням. Перевірте інший ПК або webhook."),
        BotFailure{Status:429}=>T("Telegram просит повторить позже.","Telegram просить повторити пізніше."),
        BotFailure=>T("Нет ответа Telegram. Проверьте интернет.","Telegram не відповідає. Перевірте інтернет."),
        _=>T("Не удалось прочитать или сохранить настройки бота.","Не вдалося прочитати або зберегти налаштування бота.")
    };
    async Task StartPhoneBot()
    {
        if(botBusy||!ServiceRunning||!state.ComparisonPrimary||phoneBot!=null||botAccess is not {} config)return;
        var api=BotConnection(config.Token);
        var session=phoneBot=new JarvisBotSession(api,config,BotFile,state.Language=="uk",
            ()=>ServiceRunning&&state.ComparisonPrimary&&!closingWindow,
            note=>{botNote=note;refreshBotPanel?.Invoke();},
            person=>{
                refreshBotPanel?.Invoke();
                if(person!=null)ShowNotice(NoticeLevel.Warning,AssistantName,T("Запрос доступа · ","Запит доступу · ")+person.Name,
                    actionLabel:T("Проверить","Перевірити"),action:AssistantPreferences);
            },AskModel,()=>state.ComputerName+"\n"+OutputLabel()+"\n"+T("В очереди","У черзі")+" · "+state.SongQueue.Count,
            ()=>string.Join("\n",jarvisPage.Notes.Select(x=>x.Text))){Control=RoutePhone,QueueSnapshot=()=>state.SongQueue.ToArray(),
                Paired=()=>computerPair is {Saved:true},CurrentPreview=()=>state.OpenSong+"|"+previewSlide+"|"+state.BiblePreviewActive,
                Prepare=PhoneDraft,Remember=PhoneRemember,
                Incoming=PhoneIncoming,Transcribe=PhoneVoice,EditPreview=PhoneEditPreview,
                CanChange=()=>ServiceRunning&&!state.PhoneLocked&&!closingWindow,LockVersion=()=>phoneEpoch};
        BindSending(session);
        botNote=T("Подключение…","З’єднання…");refreshBotPanel?.Invoke();
        try{await session.Run();}
        catch(OperationCanceledException){}
        catch(Exception e){if(phoneBot==session)botNote=BotError(e);}
        finally{if(phoneBot==session){phoneBot=null;refreshBotPanel?.Invoke();}}
    }
    internal byte[] BotAvatar()
    {
        var icon=JarvisIcon();icon.Margin=new Thickness(0);
        var box=new Viewbox{Child=icon,Margin=new Thickness(38)};
        var square=new Grid{Background=bg,Children={box}};
        square.Measure(new Size(640,640));square.Arrange(new Rect(0,0,640,640));square.UpdateLayout();
        var image=new RenderTargetBitmap(640,640,96,96,PixelFormats.Pbgra32);image.Render(square);
        var encoder=new JpegBitmapEncoder{QualityLevel=95};encoder.Frames.Add(BitmapFrame.Create(image));
        using var data=new MemoryStream();encoder.Save(data);return data.ToArray();
    }
    void LoadPhoneBot()
    {
        if(!botRead)
        {
            botRead=true;
            try{if(File.Exists(BotFile))botAccess=JarvisBotAccess.Load(BotFile);}
            catch(Exception e){botNote=BotError(e);}
        }
    }
    void BotSettings(StackPanel form)
    {
        LoadPhoneBot();
        var panel=new StackPanel{Tag="BotSettings",Background=bg,Margin=new Thickness(3,4,3,12)};form.Children.Add(panel);
        var field=new PasswordBox{Tag="BotToken",MaxLength=165,Background=bg,Foreground=fg,BorderBrush=muted,
            Padding=new Thickness(9,7,9,7),Margin=new Thickness(3),ToolTip="BotFather · API token"};
        async Task Work(Func<Task> action)
        {
            if(botBusy)return;
            botBusy=true;botNote=T("Проверяю…","Перевіряю…");Draw();
            try{await action();}
            catch(Exception e){botNote=BotError(e);}
            finally{botBusy=false;refreshBotPanel?.Invoke();}
        }
        async Task Connect()
        {
            string token=field.Password.Trim();field.Clear();
            var api=BotConnection(token);
            var (id,name)=await api.Identity(assistantLife.Token);
            if(closingWindow||!state.ComparisonPrimary)return;
            if(botAccess is {} previous&&previous.BotId!=id)
            {botNote=T("Другой бот. Сначала отвяжите текущего.","Інший бот. Спочатку від’єднайте поточного.");return;}
            var config=botAccess?.Connect(id,name,token)??new JarvisBotAccess(id,name,token);
            config.Save(BotFile);botAccess=config;RefreshAssistant();botNote=T("Подключён","Підключено");
        }
        void Draw()
        {
            if(closingWindow)return;
            panel.Children.Clear();
            if(!state.ComparisonPrimary)
            {
                field.Clear();
                panel.Children.Add(Text(T("Бот подключается на основном ПК.","Бот підключається на основному ПК."),true));return;
            }
            var config=botAccess;
            var header=new DockPanel();
            var icon=JarvisIcon();icon.Margin=new Thickness(3,2,10,2);header.Children.Add(icon);
            var label=Text((config==null?"J.A.R.V.I.S.":"@"+config.Username)+"  ·  "+
                (phoneBot==null?T("Выключен","Вимкнено"):T("Сеанс служения","Сеанс служіння")));
            label.FontWeight=FontWeights.SemiBold;label.VerticalAlignment=VerticalAlignment.Center;header.Children.Add(label);
            panel.Children.Add(header);
            if(botNote!="")panel.Children.Add(new TextBlock{Tag="BotInfo",Text=botNote,Foreground=accent,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4)});
            var actions=new WrapPanel{IsEnabled=!botBusy};
            Button Add(string name,string tag,Action action)
            {
                var b=Button(name,action);b.Tag=tag;actions.Children.Add(b);return b;
            }
            if(config!=null)
            {
                if(phoneBot==null)
                {
                    if(ServiceRunning)Add(T("Включить бота","Увімкнути бота"),"BotStart",()=>_=StartPhoneBot()).Style=(Style)FindResource("AccentButton");
                    else Add(T("Начать служение…","Почати служіння…"),"BotService",ShowService);
                }
                else Add(T("Остановить бота","Зупинити бота"),"BotStop",StopPhoneBot);
                Add(T("Открыть чат","Відкрити чат"),"BotOpen",()=>_=OpenPhoneChat());
                panel.Children.Add(actions);
                panel.Children.Add(Text(T("Включите бота во время служения и отправьте /start в личном чате. Завершение служения отключит бота. Старые сообщения пропускаются.",
                    "Увімкніть бота під час служіння й надішліть /start у приватному чаті. Завершення служіння вимкне бота. Старі повідомлення пропускаються."),true));
                BotPeople(panel,config,phoneBot,note=>{botNote=note;Draw();});
                if(phoneBot!=null){field.Clear();return;}
            }
            var entry=new StackPanel{IsEnabled=!botBusy};
            entry.Children.Add(Text(T("Создайте отдельного бота в @BotFather командой /newbot. Вставьте токен ниже. Он хранится в защищённом профиле Windows.",
                "Створіть окремого бота в @BotFather командою /newbot. Вставте токен нижче. Він зберігається в захищеному профілі Windows."),true));
            // Detach the reusable masked field from the previous form.
            if(field.Parent is Panel parent)parent.Children.Remove(field);
            entry.Children.Add(field);
            actions=new WrapPanel();
            Add(T("Проверить и сохранить","Перевірити й зберегти"),"BotConnect",()=>_=Work(Connect));
            Add("BotFather","BotFather",()=>TelegramOpenLink("https://t.me/BotFather"));
            if(config!=null)
            {
                Add(T("Установить аватар J.A.R.V.I.S.","Встановити аватар J.A.R.V.I.S."),"BotAvatar",()=>_=Work(async()=>{
                    await BotConnection(config.Token).SetAvatar(BotAvatar(),assistantLife.Token);
                    botNote=T("Аватар обновлён","Аватар оновлено");
                }));
                Add(T("Отвязать…","Від’єднати…"),"BotRemove",()=>{
                    if(!AppDialogs.Confirm(this,T("Отвязать бота?","Від’єднати бота?"),
                        T("Токен, список доступа и журнал бота будут удалены с ПК.","Токен, список доступу й журнал бота буде видалено з ПК."),()=>{},state.Language=="uk"))return;
                    try{File.Delete(BotFile);botAccess=null;RefreshAssistant();field.Clear();botNote="";}
                    catch(Exception e){botNote=BotError(e);}Draw();
                });
            }
            entry.Children.Add(actions);
            if(config==null)panel.Children.Add(entry);
            else panel.Children.Add(new Expander{Header=T("Токен и оформление","Токен та оформлення"),Content=entry});
        }
        refreshBotPanel=Draw;Draw();
    }
}
