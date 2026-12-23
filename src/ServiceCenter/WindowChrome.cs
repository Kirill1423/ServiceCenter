using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ServiceCenter;
public sealed partial class MainWindow
{
    readonly ScrollViewer workScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
    bool closingWindow,closeReady;
    void InitChrome(){InitOperatorBounds();workScroll.PreviewMouseWheel+=SettingsWheel;InitBibleFocusKeys();}
    void SettingsWheel(object sender,MouseWheelEventArgs e)
    {
        if(center.Content is not FrameworkElement{Tag:"Settings"}||workScroll.ScrollableHeight<=0)return;
        if(e.OriginalSource is DependencyObject source){for(DependencyObject? node=source;node!=null;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))if(node is ComboBox{IsDropDownOpen:true})return;}
        double step=e.Delta/120d*Math.Max(1,SystemParameters.WheelScrollLines)*state.FontSize*1.6;
        workScroll.ScrollToVerticalOffset(Math.Clamp(workScroll.VerticalOffset-step,0,workScroll.ScrollableHeight));e.Handled=true;
    }
    void InstallScrollStyles()
    {
        Resources.MergedDictionaries.Clear();
        Resources["ScrollRailBrush"]=bg;Resources["ScrollGripBrush"]=muted;Resources["ScrollActiveBrush"]=accent;
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/ServiceCenter;component/ScrollStyles.xaml",UriKind.Relative)});
    }
    void SaveWork(){if(TryPersist())ShowNotice(NoticeLevel.Success,T("Сохранено","Збережено"));}
    async void SaveAndClose(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closingWindow)return;
        if(ServiceRunning&&!ConfirmServiceClose())return;
        if(noteEditor!=null){noteEditor.Close();if(noteEditor!=null)return;}
        closingWindow=true;presenterOpenCancel?.Cancel();serviceCheck?.Cancel();
        try
        {
            Capture();store.Save(state);CloseVideoPane();componentJob?.Cancel();try{await StopComputer();}finally{await StopComponentWork();}await CloseComparison();await StopPreparation();
            if(output!=null)await output.ShutdownAsync();
            await StopSpeech();await StopTelegram();saveTimer.Stop();ClearServiceCheckpoint();
            state.CleanExit=true;store.Save(state);
            if(preparedUpdater!=null)
            {
                using var helper=System.Diagnostics.Process.Start(preparedUpdater)??throw new System.IO.IOException();
            }
            closeReady=true;Close();
        }
        catch(Exception ex){preparedUpdater=null;state.CleanExit=false;closingWindow=false;AppDialogs.Error(this,T("Не удалось закрыть программу","Не вдалося закрити програму"),ex,state.Language=="uk",NoticeLevel.Critical);}
    }
}
