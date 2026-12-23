using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
namespace ServiceCenter;
public sealed partial class MainWindow
{
    bool workspaceBuilt;
    WrapPanel workspaceToolbar=null!;
    Border bibleFrame=null!,queueFrame=null!,telegramFrame=null!,materialsFrame=null!,searchFrame=null!;
    readonly Dictionary<string,ContentControl> panelBodies=new();
    readonly Dictionary<string,Button> panelRails=new();
    void FitWorkspaceRows(){if(panels.RowDefinitions.Count<4||panels.ActualHeight<=0)return;double available=panels.ActualHeight-panels.RowDefinitions[0].ActualHeight-panels.RowDefinitions[2].ActualHeight-panels.RowDefinitions[3].ActualHeight;double minimum=Math.Clamp(available,0,260);if(Math.Abs(panels.RowDefinitions[1].MinHeight-minimum)>.5)panels.RowDefinitions[1].MinHeight=minimum;}
    void RefreshWorkspace(){FontSize=state.FontSize;RefreshCommandLabels();CloseSearch();panelBodies["bible"].Content=BiblePane();panelBodies["queue"].Content=LibraryPane();searchFrame.Child=SearchPane();panelBodies["materials"].Content=MaterialsPane();RefreshTitleCommands();RefreshUnigramPlaceholder();ApplyWorkspaceLayout();Presenter();}
    void HighlightWorkspaceTab(string key){foreach(var b in workspaceToolbar.Children.OfType<Button>())if(b.Tag is string tag&&tag.StartsWith("WorkspaceMode:"))b.Style=(Style)FindResource(tag=="WorkspaceMode:"+key?"ActiveTitleCommand":"TitleCommand");}
    string PanelName(string key)=>key switch{"bible"=>T("Библия","Біблія"),"queue"=>state.PlanMode?T("Сценарий","Сценарій"):T("Очередь песен","Черга пісень"),"telegram"=>"Telegram",_=>T("Материалы","Матеріали")};
    Border PanelFrame(string key)=>key switch{"bible"=>bibleFrame,"queue"=>queueFrame,"telegram"=>telegramFrame,_=>materialsFrame};
    bool PanelVisible(string key)=>key switch{"bible"=>Layout.BibleVisible,"queue"=>Layout.QueueVisible,"telegram"=>Layout.TelegramVisible,_=>Layout.MaterialsVisible};
    void AddPanelCommands()
    {
        foreach(string key in new[]{"bible","queue","telegram","materials"})
        {
            var frame=PanelFrame(key);var original=frame.Child;frame.Child=null;var body=new ContentControl{Content=original,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};panelBodies[key]=body;
            if(key=="materials")frame.Child=body;
            else
            {
            var dock=new DockPanel();var heading=new DockPanel{Height=26};var hide=Button("−",()=>ToggleWorkspacePanel(key));hide.Tag="PanelToggle:"+key;hide.Padding=new Thickness(4,0,4,0);hide.Margin=new Thickness(1);hide.MinWidth=24;hide.ToolTip=T("Скрыть панель","Приховати панель")+" · "+PanelName(key);System.Windows.Automation.AutomationProperties.SetName(hide,(string)hide.ToolTip);DockPanel.SetDock(hide,Dock.Right);heading.Children.Add(hide);if(key=="queue")heading.Children.Add(PlanTabs());else heading.Children.Add(new TextBlock{Text=PanelName(key),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,0,0),FontWeight=FontWeights.SemiBold,FontSize=12});DockPanel.SetDock(heading,Dock.Top);dock.Children.Add(heading);dock.Children.Add(body);frame.Child=dock;
            }
            var rail=Button("",()=>ToggleWorkspacePanel(key));rail.Tag="PanelRestore:"+key;rail.Margin=new Thickness(0);rail.Padding=new Thickness(2);rail.ToolTip=T("Развернуть: ","Розгорнути: ")+PanelName(key);System.Windows.Automation.AutomationProperties.SetName(rail,(string)rail.ToolTip);rail.Content=new TextBlock{Text="›  "+PanelName(key),LayoutTransform=key=="materials"?Transform.Identity:new RotateTransform(-90)};
            Grid.SetColumn(rail,key switch{"bible"=>0,"queue"=>4,"telegram"=>6,_=>2});Grid.SetRow(rail,key=="queue"?1:key=="materials"?3:0);if(key is "bible" or "telegram")Grid.SetRowSpan(rail,4);if(key=="materials")Grid.SetColumnSpan(rail,3);panels.Children.Add(rail);panelRails[key]=rail;
        }
    }
    void UpdatePanelCommands(){foreach(var pair in panelRails){pair.Value.Visibility=PanelVisible(pair.Key)?Visibility.Collapsed:Visibility.Visible;pair.Value.ToolTip=T("Развернуть: ","Розгорнути: ")+PanelName(pair.Key);System.Windows.Automation.AutomationProperties.SetName(pair.Value,(string)pair.Value.ToolTip);((TextBlock)pair.Value.Content).Text="›  "+PanelName(pair.Key);if(pair.Key=="materials")continue;var heading=((DockPanel)PanelFrame(pair.Key).Child).Children.OfType<DockPanel>().First();if(pair.Key=="queue")UpdatePlanTabs();else heading.Children.OfType<TextBlock>().First().Text=PanelName(pair.Key);var hide=heading.Children.OfType<Button>().First();hide.ToolTip=T("Скрыть панель","Приховати панель")+" · "+PanelName(pair.Key);System.Windows.Automation.AutomationProperties.SetName(hide,(string)hide.ToolTip);}}
    void ToggleWorkspacePanel(string key){CaptureLayout();var l=Layout;switch(key){case "bible":l.BibleVisible=!l.BibleVisible;break;case "queue":l.QueueVisible=!l.QueueVisible;break;case "telegram":l.TelegramVisible=!l.TelegramVisible;break;case "materials":l.MaterialsVisible=!l.MaterialsVisible;break;default:throw new ArgumentException(nameof(key));}LeaveView(key,PanelVisible(key)?null:PanelFrame(key));ApplyWorkspaceLayout();AnimatePanel(key);Persist();}
    void AddSideSplitter(int column){var thumb=new Thumb{Width=5,Cursor=Cursors.SizeWE,Background=bg,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Tag="SideSplitter:"+column};var shape=new FrameworkElementFactory(typeof(Border));shape.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});thumb.Template=new ControlTemplate(typeof(Thumb)){VisualTree=shape};thumb.MouseEnter+=(_,_)=>thumb.Background=accent;thumb.MouseLeave+=(_,_)=>thumb.Background=bg;Grid.SetColumn(thumb,column);Grid.SetRow(thumb,column==3?1:0);Grid.SetRowSpan(thumb,column==3?1:4);thumb.DragStarted+=(_,_)=>CaptureLayout();thumb.DragDelta+=(_,e)=>ResizeSidePanel(column,e.HorizontalChange);thumb.DragCompleted+=(_,_)=>{CaptureLayout();Schedule();};panels.Children.Add(thumb);}
    void ResizeSidePanel(int column,double delta)
    {
        CaptureLayout();var l=Layout;string key=column switch{1=>"bible",3=>"queue",_=>"telegram"};if(!PanelVisible(key))return;
        double other=(key!="bible"?(l.BibleVisible?panels.ColumnDefinitions[0].ActualWidth:26):0)+(key!="queue"?(l.QueueVisible?panels.ColumnDefinitions[4].ActualWidth:26):0)+(key!="telegram"?(l.TelegramVisible?panels.ColumnDefinitions[6].ActualWidth:26):0);
        int index=column==1?0:column==3?4:6;double width=Math.Clamp(panels.ColumnDefinitions[index].ActualWidth+(column==1?delta:-delta),120,Math.Max(120,panels.ActualWidth-other-320));if(column==1)l.Bible=width;else if(column==3)l.Library=width;else l.Telegram=width;ApplyWorkspaceLayout();
    }
    void ApplyWorkspaceLayout()
    {
        var l=Layout;double available=panels.ActualWidth>0?panels.ActualWidth:Width;if(!l.PixelWidths){double unit=Math.Max(700,available-30)/(l.Bible+l.Work+l.Library+l.Telegram);l.Bible=Math.Max(180,l.Bible*unit);l.Library=Math.Max(180,l.Library*unit);l.Telegram=Math.Max(300,l.Telegram*unit);l.PixelWidths=true;}
        double wanted=(l.BibleVisible?l.Bible:26)+(l.QueueVisible?l.Library:26)+(l.TelegramVisible?l.Telegram:26);double scale=Math.Min(1,Math.Max(360,available-300)/wanted);
        void Side(int index,Border frame,bool visible,double width){var column=panels.ColumnDefinitions[index];column.MinWidth=visible?120:26;column.Width=new GridLength(visible?Math.Max(120,width*scale):26);frame.Visibility=visible?Visibility.Visible:Visibility.Hidden;}
        Side(0,bibleFrame,l.BibleVisible,l.Bible);Side(4,queueFrame,l.QueueVisible,l.Library);Side(6,telegramFrame,l.TelegramVisible,l.Telegram);panels.ColumnDefinitions[2].Width=new GridLength(1,GridUnitType.Star);
        foreach(int col in new[]{1,3,5}){bool visible=col switch{1=>l.BibleVisible,3=>l.QueueVisible,_=>l.TelegramVisible};panels.ColumnDefinitions[col].MinWidth=visible?5:0;panels.ColumnDefinitions[col].Width=new GridLength(visible?5:0);foreach(var splitter in panels.Children.OfType<Thumb>().Where(s=>Grid.GetColumn(s)==col))splitter.Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
        panels.RowDefinitions[3].MinHeight=l.MaterialsVisible?90:26;panels.RowDefinitions[3].Height=new GridLength(l.MaterialsVisible?Math.Clamp(l.Bottom,90,600):26);panels.RowDefinitions[2].Height=new GridLength(l.MaterialsVisible?5:0);materialsFrame.Visibility=l.MaterialsVisible?Visibility.Visible:Visibility.Hidden;foreach(var split in panels.Children.OfType<GridSplitter>().Where(s=>Grid.GetRow(s)==2))split.Visibility=l.MaterialsVisible?Visibility.Visible:Visibility.Collapsed;panels.UpdateLayout();UpdatePanelCommands();
    }
}
