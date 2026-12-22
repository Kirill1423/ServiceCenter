using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    Button phonePin=null!,assistantPin=null!,assistantSend=null!,assistantOptions=null!,assistantErase=null!;
    TextBlock assistantTitle=null!,assistantLine=null!,assistantPrompt=null!;
    TextBox assistantInput=null!;
    DockPanel assistantPanel=null!;
    ScrollViewer assistantScroll=null!;
    StackPanel chatLog=null!,assistantTools=null!;
    readonly List<Turn> dialogTurns=new();
    CancellationTokenSource? assistantWork,verseWork;
    bool assistantOpen,assistantUnread;
    VerseHint? currentHint;
    Button? speechHint;

    Grid JarvisIcon()
    {
        var star=new Grid{Width=36,Height=36,Margin=new Thickness(0,0,9,0)};
        star.Children.Add(new System.Windows.Shapes.Ellipse{Fill=bg,Stroke=accent,StrokeThickness=1.5});
        star.Children.Add(new System.Windows.Shapes.Ellipse{Margin=new Thickness(4),Stroke=accent,Opacity=.8,StrokeThickness=2,StrokeDashArray=new DoubleCollection{5,2,1,2}});
        star.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M14,11 L22,11 L22,21 L18,25 L13,21"),Stroke=accent,
            StrokeThickness=2.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round});
        return star;
    }

    void BuildAssistant(Grid panel)
    {
        panel.RowDefinitions.Add(new(){Height=GridLength.Auto});panel.RowDefinitions.Add(new());
        assistantPin=Button("",()=>OpenAssistant(!assistantOpen));
        assistantPin.Tag="AssistantPin";assistantPin.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        assistantPin.Padding=new Thickness(9,6,9,6);assistantPin.Margin=new Thickness(3,0,3,4);
        var pin=new DockPanel();
        LoadPhoneBot();
        phonePin=Button("",()=>_=OpenPhoneChat());
        phonePin.Tag="JarvisBotPin";
        phonePin.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        phonePin.Padding=new Thickness(9,6,9,6);phonePin.Margin=new Thickness(3,0,3,4);
        var phoneRow=new DockPanel();
        phoneRow.Children.Add(JarvisIcon());
        var local=Button("PC",()=>OpenAssistant(!assistantOpen));
        local.Tag="LocalJarvis";local.ToolTip=T("Встроенный чат на ПК","Вбудований чат на ПК");
        DockPanel.SetDock(local,Dock.Right);
        var pins=new DockPanel();pins.Children.Add(local);pins.Children.Add(phonePin);
        phonePin.Content=phoneRow;

        var star=JarvisIcon();
        pin.Children.Add(star);
        var mark=new TextBlock{Text="",FontFamily=new FontFamily("Segoe MDL2 Assets"),Foreground=muted,VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(mark,Dock.Right);pin.Children.Add(mark);
        assistantTitle=new TextBlock{FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
        assistantLine=new TextBlock{FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=muted};
        pin.Children.Add(new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={assistantTitle,assistantLine}});
        assistantPin.Content=pin;panel.Children.Add(assistantPin);
        Grid.SetRow(unigramView,1);panel.Children.Add(unigramView);
        assistantPanel=new DockPanel{Tag="AssistantChat",Visibility=Visibility.Collapsed,Background=bg};
        Grid.SetRow(assistantPanel,1);panel.Children.Add(assistantPanel);
        var head=new DockPanel{Margin=new Thickness(4)};
        assistantOptions=Button("⚙",AssistantPreferences);assistantOptions.Tag="AssistantPreferences";
        assistantErase=Button("⋯",JarvisMenu);
        foreach(var item in new[]{assistantOptions,assistantErase}){DockPanel.SetDock(item,Dock.Right);head.Children.Add(item);}
        assistantPrompt=new TextBlock{FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};
        head.Children.Add(assistantPrompt);DockPanel.SetDock(head,Dock.Top);assistantPanel.Children.Add(head);
        assistantInput=new TextBox{Tag="AssistantInput",MaxLength=2400,TextWrapping=TextWrapping.Wrap,MinWidth=30,MaxHeight=90,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            AcceptsReturn=true,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(3)};
        assistantInput.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;if(assistantWork==null)SendAssistant();}};
        assistantSend=Button("➤",()=>{if(assistantWork!=null)assistantWork.Cancel();else SendAssistant();});
        assistantSend.Tag="AssistantSend";assistantSend.MinWidth=36;
        var composer=new DockPanel{Margin=new Thickness(3)};DockPanel.SetDock(assistantSend,Dock.Right);
        var attach=Button("",ChooseAttachment);
        attach.FontFamily=new FontFamily("Segoe MDL2 Assets");attach.MinWidth=34;attach.Tag="JarvisAttach";
        attach.ToolTip=T("Прикрепить изображение или документ","Прикріпити зображення або документ");
        composer.Children.Add(attach);
        assistantInput.PreviewKeyDown+=PasteAttachment;
        composer.Children.Add(assistantSend);composer.Children.Add(assistantInput);
        DockPanel.SetDock(composer,Dock.Bottom);assistantPanel.Children.Add(composer);
        assistantTools=new StackPanel{Margin=new Thickness(5,0,5,2)};
        var toolsArea=new ScrollViewer{Content=assistantTools,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        DockPanel.SetDock(toolsArea,Dock.Bottom);assistantPanel.Children.Add(toolsArea);
        chatLog=new StackPanel{Margin=new Thickness(7,2,7,8)};
        assistantScroll=new ScrollViewer{Content=chatLog,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        assistantPanel.Children.Add(assistantScroll);InitJarvis();
        Closed+=async(_,_)=>{StopPhoneBot();assistantLife.Cancel();verseWork?.Cancel();StopDelegation();if(assistantRelay!=null)await assistantRelay.DisposeAsync();};
    }
    void OpenAssistant(bool open=true)
    {
        if(open&&!PanelVisible("telegram"))ToggleWorkspacePanel("telegram");
        assistantOpen=open;
        if(open)assistantUnread=false;
        unigramView.Visibility=open?Visibility.Hidden:Visibility.Visible;
        assistantPanel.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        RefreshAssistant();
        if(open){assistantInput.Focus();assistantScroll.ScrollToEnd();}
        else unigramView.Focus();
    }
    void RefreshAssistant()
    {
        if(assistantPin==null)return;
        bool linked=botAccess!=null;
        var pins=(DockPanel)phonePin.Parent;
        if(unigramView.Parent is Grid host)
        {
            UIElement rowToShow=linked?pins:assistantPin;
            UIElement previous=linked?assistantPin:pins;
            if(host.Children.Contains(previous))
            {
                host.Children.Remove(previous);
                host.Children.Insert(0,rowToShow);
            }
        }
        if(botAccess is {} bot)
        {
            var row=(DockPanel)phonePin.Content;
            if(row.Children.Count==1)row.Children.Add(new TextBlock{FontWeight=FontWeights.SemiBold,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
            ((TextBlock)row.Children[1]).Text=AssistantName+" · Telegram";
            phonePin.ToolTip="@"+bot.Username;
        }
        assistantTitle.Text=assistantOpen?"←  Telegram":AssistantName;
        assistantLine.Text=assistantOpen?T("Вернуться к чатам","Повернутися до чатів"):
            assistantUnread?T("Получен ответ","Отримано відповідь"):
            conversations.Count>0?T("Жду ответов · ","Чекаю на відповіді · ")+conversations.Count:
            T("Помощник оператора","Помічник оператора");
        assistantLine.Foreground=assistantUnread?accent:muted;
        assistantPin.ToolTip=assistantTitle.Text;
        System.Windows.Automation.AutomationProperties.SetName(assistantPin,assistantTitle.Text);
        assistantPrompt.Text=AssistantName;
        assistantPrompt.ToolTip=assistantPair==null?state.AssistantModel:T("Модель на другом ПК","Модель на іншому ПК");
        assistantOptions.ToolTip=T("Настройки помощника","Налаштування помічника");
        assistantErase.ToolTip=T("Память, поручения и история","Пам’ять, доручення та історія");
        assistantInput.ToolTip=T("Вопрос или ссылка на стих · Enter","Запитання або посилання на вірш · Enter");
        assistantSend.Content=assistantWork==null?"➤":"■";
        assistantSend.ToolTip=assistantWork==null?T("Спросить","Запитати"):T("Остановить","Зупинити");
        if(chatLog.Children.Count==0||chatLog.Children.Count==1&&chatLog.Children[0] is Border{Tag:"Greeting"})
        {
            chatLog.Children.Clear();
            Bubble(T("Сэр, я Джарвис. Чем могу помочь?\n\nНапример, «Открой первую песню и перейди на второй слайд» или «Попроси у Ивана список песен».",
                "Сер, я Джарвіс. Чим можу допомогти?\n\nНаприклад, «Відкрий першу пісню й перейди на другий слайд» або «Попроси в Івана список пісень»."),false,"Greeting",false);
        }
    }
    void ClearAssistant()
    {
        if(conversations.Count>0||assistantWork!=null){assistantPrompt.Text=T("Сначала завершите задачу","Спочатку завершіть завдання");return;}
        if(!AppDialogs.Confirm(this,T("Очистить историю Джарвиса?","Очистити історію Джарвіса?"),
            sharedPair!=null||shareJournalActive?T("Чат очистится у всех подключённых операторов. Записи памяти останутся.","Чат очиститься у всіх підключених операторів. Записи пам’яті залишаться."):
            T("Записи памяти останутся.","Записи пам’яті залишаться."),()=>{},state.Language=="uk"))return;
        SubmitChange(new("clear"),()=>{songChoice=null;ForgetProposal();contactChoice=null;chatLog.Children.Clear();renderedLines.Clear();dialogTurns.Clear();assistantInput.Clear();assistantUnread=false;RefreshAssistant();});
    }
    StackPanel Bubble(string body,bool mine=false,string? tag=null,bool save=true,bool dialogue=false)
    {
        var text=Text(body);text.Margin=new Thickness(0);text.FontSize=Math.Max(13,state.FontSize);
        var content=new StackPanel{Children={text}};
        var card=new Border{Tag=tag,Background=surface,Child=content,Padding=new Thickness(11,9,11,9),CornerRadius=new CornerRadius(10),
            BorderBrush=accent,BorderThickness=mine?new Thickness(0,0,2,0):new Thickness(0),
            Margin=mine?new Thickness(22,5,0,3):new Thickness(0,5,15,3)};
        chatLog.Children.Add(card);
        while(chatLog.Children.Count>160)chatLog.Children.RemoveAt(0);
        if(save&&!string.IsNullOrWhiteSpace(body))RememberLine(body,mine,dialogue);
        assistantScroll.ScrollToEnd();return content;
    }
    async void AssistantAction(Func<CancellationToken,Task> action)
    {
        if(assistantWork!=null||closingWindow)return;
        if(modelJob!=null){Bubble(T("Дождитесь завершения проверки или загрузки модели.","Дочекайтеся завершення перевірки або завантаження моделі."));return;}
        using var job=assistantWork=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token);
        RefreshAssistant();assistantPrompt.Text=T("Работаю…","Працюю…");
        try{await action(job.Token);}
        catch(OperationCanceledException){if(!closingWindow)Bubble(job.IsCancellationRequested?T("Остановлено","Зупинено"):T("Время ожидания истекло","Час очікування вичерпано"));}
        catch(Exception ex)
        {
            if(!closingWindow)Bubble(ex.Message,save:false);
        }
        finally{assistantWork=null;if(!closingWindow)RefreshAssistant();}
    }
    void SendAssistant(bool verseOnly=false)
    {
        if(assistantWork!=null||modelJob!=null)return;
        var query=assistantInput.Text.Trim();
        var attachment=jarvisAttachment;
        if(query.Length==0&&attachment==null){assistantInput.Focus();return;}
        assistantInput.Clear();SetAttachment(null);
        AssistantAction(async token=>{
            if(attachment!=null){contactChoice=null;DropSongChoice();ForgetProposal();Bubble(attachment.Name+"\n"+query,true);await AnalyzeAttachment(attachment,query,token);return;}
            await RunJarvis(query,token);
        });
    }
    void VerseCard(VerseHint hint)=>Bubble(hint.Reference+"\n"+hint.Verse.Text).Children.Add(
        Button(T("Предпросмотр","Передперегляд"),()=>PreviewHint(hint)));
    void PreviewHint(VerseHint hint)
    {
        if(state.BiblePrimary!=hint.Translation){status.Text=T("Перевод Библии изменился","Переклад Біблії змінився");return;}
        if(!PanelVisible("bible"))ToggleWorkspacePanel("bible");
        state.BibleBook=hint.Verse.Book;state.BibleChapter=hint.Verse.Chapter;state.BibleSelected=[hint.Verse.Number];
        LoadBibleNavigation();SaveBibleSelection();StageBible(MakeBibleRows([hint.Verse]),false);
        if(bibleVerses.SelectedItem!=null)bibleVerses.ScrollIntoView(bibleVerses.SelectedItem);
    }
    Button CreateHintButton()
    {
        speechHint=Button("",()=>{if(currentHint!=null)PreviewHint(currentHint);});
        speechHint.Tag="VerseHint";speechHint.Visibility=Visibility.Collapsed;speechHint.Foreground=accent;
        return speechHint;
    }
    async void SuggestVerse(string text)
    {
        verseWork?.Cancel();verseWork=null;
        if(speechHint==null)return;
        if(!state.VerseSuggestions||state.BiblePrimary is not string id||string.IsNullOrWhiteSpace(text))
        {currentHint=null;speechHint.Visibility=Visibility.Collapsed;return;}
        using var work=verseWork=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token);
        try
        {
            await Task.Delay(110,work.Token);
            var hint=await Task.Run(()=>VerseHints.Find(bible,id,text,work.Token),work.Token);
            if(work.IsCancellationRequested||id!=state.BiblePrimary)return;
            currentHint=hint;speechHint.Visibility=hint==null?Visibility.Collapsed:Visibility.Visible;
            if(hint!=null){speechHint.Content=hint.Reference+T(" · Предпросмотр"," · Передперегляд");speechHint.ToolTip=Text(hint.Verse.Text);((TextBlock)speechHint.ToolTip).MaxWidth=360;}
        }
        catch(OperationCanceledException){}
        catch(Exception){if(!work.IsCancellationRequested)speechHint.Visibility=Visibility.Collapsed;}
        finally{if(verseWork==work)verseWork=null;}
    }
}
