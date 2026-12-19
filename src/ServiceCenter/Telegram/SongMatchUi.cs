using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ServiceCenter.Telegram;

namespace ServiceCenter;

public sealed partial class MainWindow
{
    sealed class SongMatchSelection
    {
        public CheckBox Check {get;}=new(){Margin=new Thickness(3)};
        public SongCandidate? Candidate {get;set;}
    }
    sealed record CandidateChoice(SongCandidate Candidate,string Label){public override string ToString()=>Label;}
    List<SongMatchSelection> SongMatchCards(IEnumerable<string> titles,SongSearchResult found,Panel results)
    {
        var choices=new List<SongMatchSelection>();
        foreach(var group in TelegramSongs.Group(titles,found.Candidates))
        {
            var choice=new SongMatchSelection{Candidate=group.Variants.FirstOrDefault()};choices.Add(choice);
            choice.Check.Content=new TextBlock{Text=group.Title,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};choice.Check.IsEnabled=choice.Candidate!=null;
            var body=new StackPanel();body.Children.Add(choice.Check);
            string Label(SongCandidate c)=>c.Name+"\n"+(c.Message!=null?"Telegram · ":"")+(c.Message!=null?c.Source:T("Папки презентаций","Папки презентацій"));
            var summary=Text(choice.Candidate==null?T("Не найдено","Не знайдено"):Label(choice.Candidate),true);body.Children.Add(summary);
            if(group.Variants.Count>1)
            {
                var variants=new ListBox{ItemsSource=group.Variants.Select(c=>new CandidateChoice(c,Label(c))).ToArray(),MaxHeight=230,SelectedIndex=0,Margin=new Thickness(3)};
                VirtualizingPanel.SetIsVirtualizing(variants,true);VirtualizingPanel.SetVirtualizationMode(variants,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(variants,true);ScrollViewer.SetHorizontalScrollBarVisibility(variants,ScrollBarVisibility.Disabled);
                var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding(nameof(CandidateChoice.Label)));label.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);variants.ItemTemplate=new DataTemplate{VisualTree=label};
                variants.SelectionChanged+=(_,_)=>{if(variants.SelectedItem is CandidateChoice item){choice.Candidate=item.Candidate;summary.Text=Label(item.Candidate);}};
                body.Children.Add(new Expander{Header=T("Варианты · ","Варіанти · ")+group.Variants.Count,Content=variants,Margin=new Thickness(3),IsExpanded=false});
            }
            var card=new Border{Style=(Style)FindResource("SettingsCard"),Child=body,Margin=new Thickness(0,0,0,10),Padding=new Thickness(10)};results.Children.Add(card);
        }
        return choices;
    }
}
