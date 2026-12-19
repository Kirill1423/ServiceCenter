// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shell;
namespace ServiceCenter;
public sealed partial class MainWindow
{
    const int TitleHeight=36;
    Button minimizeButton=null!,zoomButton=null!,closeButton=null!;

    UIElement CreateTitleBar()
    {
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=TitleHeight,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        var bar=new DockPanel{Height=TitleHeight,Background=surface};
        var caption=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,4,0)};
        Button Caption(string id,Action command)
        {
            var control=new Button{Style=(Style)FindResource("WindowCaptionButton"),Tag=id};
            control.Click+=(_,_)=>command();
            AutomationProperties.SetAutomationId(control,id);
            WindowChrome.SetIsHitTestVisibleInChrome(control,true);
            caption.Children.Add(control);
            return control;
        }
        minimizeButton=Caption("WindowMinimize",()=>SystemCommands.MinimizeWindow(this));
        zoomButton=Caption("WindowZoom",()=>{
            if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        closeButton=Caption("WindowClose",()=>SystemCommands.CloseWindow(this));
        StateChanged+=(_,_)=>UpdateCaptions();
        DockPanel.SetDock(caption,Dock.Right);
        bar.Children.Add(caption);
        // Only commands intercept clicks. Dragging and double-clicking the title remain native.
        bar.Children.Add(workspaceToolbar);
        return bar;
    }

    void UpdateCaptions()
    {
        static void Set(Button button,string glyph,string label)
        {
            button.Content=glyph;
            button.ToolTip=label;
            AutomationProperties.SetName(button,label);
        }
        Set(minimizeButton,"\uE921",T("Свернуть","Згорнути"));
        if(WindowState==WindowState.Maximized)Set(zoomButton,"\uE923",T("Восстановить","Відновити"));
        else Set(zoomButton,"\uE922",T("Развернуть","Розгорнути"));
        Set(closeButton,"\uE8BB",T("Закрыть","Закрити"));
    }

    void RefreshTitleCommands()
    {
        UpdateCaptions();
        workspaceToolbar.Children.Clear();workspaceToolbar.Children.Add(WorkspaceBrand());var presenter=Button(T("Докладчик","Доповідач"),()=>Switch("presenter"));presenter.Tag="WorkspaceMode:presenter";workspaceToolbar.Children.Add(presenter);
        serviceButton=Button("",ShowService);serviceButton.Tag="ServiceButton";workspaceToolbar.Children.Add(serviceButton);
        var video=Button(T("Видео","Відео"),OpenVideoPane);video.Tag="WorkspaceMode:video";workspaceToolbar.Children.Add(video);
        var settings=Button(T("Настройки","Налаштування"),Settings);settings.Tag="WorkspaceMode:settings";workspaceToolbar.Children.Add(settings);workspaceToolbar.Children.Add(Button(T("История","Історія"),History));workspaceToolbar.Children.Add(Button(T("Корзина","Кошик"),Trash));
        var menu=Button("⋯",()=>{});menu.ToolTip=T("Меню программы","Меню програми");menu.ContextMenu=new ContextMenu();var open=new MenuItem{Header=T("Открыть файл…","Відкрити файл…")};open.Click+=(_,_)=>OpenPresentationDialog();menu.ContextMenu.Items.Add(open);menu.Click+=(_,_)=>{menu.ContextMenu.PlacementTarget=menu;menu.ContextMenu.IsOpen=true;};workspaceToolbar.Children.Add(menu);
        foreach(var b in workspaceToolbar.Children.OfType<Button>())
        {
            b.Height=28;
            b.FontSize=13;
            b.Margin=new Thickness(2,0,2,0);
            b.Padding=new Thickness(10,0,10,0);
            b.Style=(Style)FindResource("TitleCommand");
            WindowChrome.SetIsHitTestVisibleInChrome(b,true);
            if(b==serviceButton)UpdateServiceButton();
        }
        UpdateIndicator();
    }
}
