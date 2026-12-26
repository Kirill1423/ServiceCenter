// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using ServiceCenter.Assistant;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    DockPanel? hintPanel;
    Button? hintCycle;
    SermonSuggestion? suggestion;
    int hintIndex;
    string speechTail="",hintText="",hintState="";
    string? hintTranslation;
    long hintAt,chunkAt,processedSpeechRevision=-1;
    VerseHint? sermonContext;

    UIElement CreateHintButton()
    {
        var panel=hintPanel=new DockPanel{Visibility=Visibility.Collapsed};
        var dismiss=Button("×",()=>{ResetHints();});
        dismiss.ToolTip=T("Убрать подсказку","Прибрати підказку");dismiss.Tag="DismissVerseHint";
        DockPanel.SetDock(dismiss,Dock.Right);panel.Children.Add(dismiss);
        hintCycle=Button("",()=>{if(suggestion!=null){hintIndex=(hintIndex+1)%suggestion.Choices.Length;RenderHint();}});
        hintCycle.ToolTip=T("Другой вариант","Інший варіант");hintCycle.Tag="NextVerseHint";
        DockPanel.SetDock(hintCycle,Dock.Right);panel.Children.Add(hintCycle);
        speechHint=Button("",()=>{
            if(currentHint is not {} chosen||!state.VerseSuggestions||chosen.Translation!=state.BiblePrimary)return;
            sermonContext=chosen;PreviewHint(chosen);
        });
        speechHint.Tag="VerseHint";speechHint.Foreground=accent;
        panel.Children.Add(speechHint);
        RenderHint();
        return panel;
    }

    void ResetHints()
    {
        verseWork?.Cancel();verseWork=null;
        speechTail="";sermonContext=currentHint=null;suggestion=null;hintAt=chunkAt=0;
        RenderHint();
    }
    void RenderHint()
    {
        if(hintPanel==null||speechHint==null||hintCycle==null)return;
        hintPanel.Visibility=speechHint.Visibility=suggestion==null?Visibility.Collapsed:Visibility.Visible;
        if(suggestion==null){speechHint.Content=null;speechHint.ToolTip=null;return;}
        int count=suggestion.Choices.Length;
        currentHint=suggestion.Choices[hintIndex];
        hintCycle.Visibility=count>1?Visibility.Visible:Visibility.Collapsed;
        hintCycle.Content=$"{hintIndex+1}/{count} ›";
        string kind=suggestion.Kind switch{
            SermonMatch.Reference=>T("Ссылка","Посилання"),
            SermonMatch.Continuation=>T("По контексту","За контекстом"),
            SermonMatch.Approximate=>T("Похоже на цитату","Схоже на цитату"),
            _=>T("Цитата","Цитата")};
        speechHint.Content=new TextBlock{Text=currentHint.Reference+" · "+kind,TextTrimming=TextTrimming.CharacterEllipsis};
        speechHint.ToolTip=new TextBlock{Text=currentHint.Verse.Text+"\n\n"+T("Нажмите для предпросмотра","Натисніть для перегляду"),
            TextWrapping=TextWrapping.Wrap,MaxWidth=360};
        System.Windows.Automation.AutomationProperties.SetName(speechHint,currentHint.Reference+" · "+T("Предпросмотр","Перегляд"));
    }
    async void SuggestVerse(string text)
    {
        verseWork?.Cancel();verseWork=null;
        if(speechHint==null)return;
        long now=Environment.TickCount64;
        if(!state.VerseSuggestions||state.BiblePrimary is not string id||string.IsNullOrWhiteSpace(text))
        {ResetHints();return;}
        if(now-chunkAt>15000)speechTail="";
        var previous=speechTail;
        speechTail=string.Join(" ",BibleText.Normalize(previous+" "+text).Split(' ',StringSplitOptions.RemoveEmptyEntries).TakeLast(16));
        chunkAt=now;
        var context=now-hintAt<30000?sermonContext:null;
        using var work=verseWork=CancellationTokenSource.CreateLinkedTokenSource(assistantLife.Token);
        try
        {
            await Task.Delay(110,work.Token);
            var result=await Task.Run(()=>VerseHints.Suggest(bible,id,text,previous,context,work.Token),work.Token);
            if(work.IsCancellationRequested||id!=state.BiblePrimary||!state.VerseSuggestions||result==null)return;
            suggestion=result;hintIndex=0;hintAt=Environment.TickCount64;
            sermonContext=result.Choices.Length==1&&result.Kind!=SermonMatch.Approximate?result.Choices[0]:null;
            RenderHint();
        }
        catch(OperationCanceledException){}
        catch(Exception){if(!work.IsCancellationRequested)ResetHints();}
        finally{if(verseWork==work)verseWork=null;}
    }
}
