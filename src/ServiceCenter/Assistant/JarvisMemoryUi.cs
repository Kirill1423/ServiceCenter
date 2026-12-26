// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    JarvisJournal jarvisJournal=null!;
    JournalPage jarvisPage=JournalPage.Empty;
    readonly DispatcherTimer journalTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    string? sharedPair;
    bool refreshingJournal,journalWarning;
    Task pendingJournal=Task.CompletedTask;
    readonly HashSet<Guid> renderedLines=[];
    long journalSession;
    void InitJarvis()
    {
        jarvisJournal=new(store.DirectoryPath);
        LoadConversation(jarvisJournal.Read());
        journalTimer.Tick+=async(_,_)=>{
            if(refreshingJournal||closingWindow||!pendingJournal.IsCompleted||(!assistantOpen&&assistantRelay==null))return;
            if(sharedPair==null&&jarvisJournal.Read().Revision==jarvisPage.Revision)return;
            var epoch=journalSession;refreshingJournal=true;
            try
            {
                var page=sharedPair==null?jarvisJournal.Read():
                    await ModelRelay.Sync(sharedPair,new("read",Since:jarvisPage.Revision),assistantLife.Token);
                if(page!=null&&epoch==journalSession&&!closingWindow&&pendingJournal.IsCompleted)UpdateConversation(page);
            }
            catch(Exception){WarnJournal();}
            finally{refreshingJournal=false;}
        };
        journalTimer.Start();Closed+=(_,_)=>journalTimer.Stop();
        if(jarvisJournal.Unreadable)Loaded+=(_,_)=>WarnJournal();
    }
    void WarnJournal()
    {
        if(journalWarning||closingWindow)return;
        journalWarning=true;
        ShowNotice(NoticeLevel.Warning,"J.A.R.V.I.S.",T("Не удалось обновить память. Проверьте доступ к истории.","Не вдалося оновити пам’ять. Перевірте доступ до історії."));
    }
    void LoadConversation(JournalPage page)
    {
        journalSession++;renderedLines.Clear();chatLog.Children.Clear();dialogTurns.Clear();assistantInput.Clear();
        contactChoice=null;songChoice=null;ForgetProposal();SetAttachment(null);journalWarning=false;
        jarvisPage=page;
        foreach(var line in page.Messages.TakeLast(60))RenderSaved(line);
        pendingQuestion=Guid.Empty;
        foreach(var pair in JarvisContext.Pairs(page,state.JarvisThread).TakeLast(12))
        {
            dialogTurns.Add(new("user",pair.Question));
            dialogTurns.Add(new("assistant",pair.Reply));
        }
        RefreshAssistant();
    }
    Guid pendingQuestion;
    void NewLocalConversation()
    {
        if(assistantWork!=null||!pendingJournal.IsCompleted)
        {
            status.Text=T("Дождитесь завершения запроса.","Дочекайтеся завершення запиту.");return;
        }
        var old=state.JarvisThread;
        state.JarvisThread=Guid.NewGuid();
        if(!TryPersist()){state.JarvisThread=old;return;}
        pendingQuestion=Guid.Empty;dialogTurns.Clear();songChoice=null;contactChoice=null;
        ForgetProposal();SetAttachment(null);assistantInput.Clear();
        Bubble(T("Новый разговор на этом ПК. История и общие заметки сохранены.",
            "Нова розмова на цьому ПК. Історію та спільні нотатки збережено."),save:false);
    }
    void RenderSaved(JournalLine line)
    {
        if(renderedLines.Add(line.Id))Bubble(line.Text,line.Mine,"Stored",false);
    }
    void UpdateConversation(JournalPage page)
    {
        if(page.Revision<=jarvisPage.Revision)return;
        if(jarvisPage.Messages.Length>0&&!page.Messages.Any(m=>m.Id==jarvisPage.Messages[^1].Id))
        {
            // A paired operator cleared the shared timeline. Do not repeat any action.
            ForgetProposal();contactChoice=null;songChoice=null;chatLog.Children.Clear();dialogTurns.Clear();renderedLines.Clear();
        }
        for(int i=Math.Max(0,page.Messages.Length-60);i<page.Messages.Length;i++)
        {
            var entry=page.Messages[i];
            if(renderedLines.Contains(entry.Id))continue;
            RenderSaved(entry);

            if(!assistantOpen)assistantUnread=true;
        }
        jarvisPage=page;
        if(renderedLines.Count>350)renderedLines.IntersectWith(page.Messages.Select(m=>m.Id));
        RefreshAssistant();
    }
    void RememberLine(string body,bool mine,bool dialogue)
    {
        var id=Guid.NewGuid();renderedLines.Add(id);
        Guid reply=dialogue&&!mine?pendingQuestion:Guid.Empty;
        if(mine)pendingQuestion=dialogue?id:Guid.Empty;
        else if(dialogue)pendingQuestion=Guid.Empty;
        SubmitChange(new("append",id,body[..Math.Min(body.Length,8192)],mine,Dialogue:dialogue,
            Thread:state.JarvisThread,ReplyTo:reply));
    }
    void SubmitChange(JournalChange change,Action? done=null)
    {
        if(sharedPair==null)
        {
            try
            {
                if(jarvisJournal.Change(change) is {} page)UpdateConversation(page);
                done?.Invoke();
            }
            catch(Exception){WarnJournal();}
        }
        else pendingJournal=SendChange(pendingJournal,sharedPair,journalSession,change,done);
    }
    async Task SendChange(Task prior,string pair,long epoch,JournalChange change,Action? done)
    {
        try
        {
            await prior;
            if(epoch!=journalSession||closingWindow)return;
            await ModelRelay.Sync(pair,change,assistantLife.Token);
            if(change.Kind!="append"&&await ModelRelay.Sync(pair,new("read"),assistantLife.Token) is {} page&&epoch==journalSession)
                UpdateConversation(page);
            if(epoch==journalSession)done?.Invoke();
        }
        catch(Exception){if(epoch==journalSession)WarnJournal();}
    }
    void JarvisMenu()
    {
        var menu=new ContextMenu();
        void Item(string title,Action action){var entry=new MenuItem{Header=title};entry.Click+=(_,_)=>action();menu.Items.Add(entry);}
        Item(T("Память Джарвиса","Пам’ять Джарвіса"),MemoryDialog);
        Item(T("Начать новый разговор","Почати нову розмову"),NewLocalConversation);
        foreach(var task in conversations.Values.ToArray())
            Item(T("Перестать ждать · ","Припинити очікування · ")+task.Name,()=>CancelChat(task.Chat));
        Item(T("Очистить историю","Очистити історію"),ClearAssistant);
        menu.PlacementTarget=assistantErase;menu.IsOpen=true;
    }
    void MemoryDialog()
    {
        var body=new StackPanel{Margin=new Thickness(6)};
        var dialog=TelegramDialog(T("Память Джарвиса","Пам’ять Джарвіса"),new ScrollViewer{Content=body,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},510,510);
        void Draw()
        {
            body.Children.Clear();
            body.Children.Add(Text(sharedPair!=null||shareJournalActive?
                T("Общая память подключённых операторов","Спільна пам’ять підключених операторів"):
                T("Память этого профиля","Пам’ять цього профілю")));
            body.Children.Add(Text(T("Сохраняйте роли и предпочтения. Например, «Иван Петров — руководитель хора». Не указывайте пароли и коды.",
                "Зберігайте ролі й уподобання. Наприклад, «Іван Петренко — керівник хору». Не зазначайте паролі й коди."),true));
            void Row(JournalLine? entry)
            {
                var input=new TextBox{MaxLength=400,Text=entry?.Text??"",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3,9,3,3)};
                var actions=new WrapPanel();
                var save=Button(entry==null?T("Добавить","Додати"):T("Сохранить","Зберегти"),()=>
                {
                    if(!string.IsNullOrWhiteSpace(input.Text))SubmitChange(new("note",entry?.Id??Guid.NewGuid(),input.Text),Draw);
                });
                save.Tag="RememberFact";actions.Children.Add(save);
                if(entry!=null)actions.Children.Add(Button(T("Удалить","Видалити"),()=>
                {
                    if(AppDialogs.Confirm(dialog,T("Забыть запись?","Забути запис?"),entry.Text,()=>{},state.Language=="uk"))
                        SubmitChange(new("remove",entry.Id),Draw);
                }));
                body.Children.Add(input);body.Children.Add(actions);
            }
            if(jarvisPage.Notes.Length<50)Row(null);
            foreach(var note in jarvisPage.Notes.Reverse())Row(note);
        }
        Draw();dialog.ShowDialog();
    }
    bool shareJournalActive;
    void RecordWarning(string message)
    {
        if(assistantPin==null||closingWindow)return;
        Bubble(T("Сэр, проверьте подключение.\n","Сер, перевірте підключення.\n")+message,false,"Warning");
        assistantUnread=!assistantOpen;RefreshAssistant();
    }
}
