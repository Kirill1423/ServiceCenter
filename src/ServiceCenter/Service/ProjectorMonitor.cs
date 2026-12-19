// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter;

public sealed partial class MainWindow
{
    DisplayInfo? lastDisplay;
    long projectorRetryAt;
    void PollProjector()
    {
        if(closingWindow||output==null)return;
        output.Touch();
        if(output.TakeInterruption())
            ShowNotice(NoticeLevel.Warning,T("Показ прерван","Показ перервано"),
                T("После паузы восстановлен фон. Проверьте слайд и нажмите «На экран».",
                  "Після паузи відновлено тло. Перевірте слайд і натисніть «На екран»."));
        if(state.OutputDevice!="")
        {
            var screen=OutputDisplays().Find(d=>d.Device==state.OutputDevice&&!d.Primary);
            if(screen==null)
            {
                if(!outputDeviceLost)
                {
                    outputDeviceLost=true;
                    output.Configure(null,state.OutputColor,null);
                    if(lastDisplay!=null||state.ServiceActive)
                        ShowNotice(NoticeLevel.Warning,T("Проектор отключён","Проєктор відключено"),
                            T("Ожидаю выбранный экран.","Очікую вибраний екран."),actionLabel:T("Настройки","Налаштування"),action:OpenOutputSettings);
                }
            }
            else
            {
                bool changed=outputDeviceLost||lastDisplay!=null&&lastDisplay!=screen;
                bool retry=!output.Connected&&!output.Connecting&&Environment.TickCount64>=projectorRetryAt;
                if(changed||retry)
                {
                    // Only reuse the selected secondary display. Reconnect to the background, never replay a cue.
                    if(output.Connected||System.Diagnostics.Process.GetCurrentProcess().ProcessName=="ServiceCenter")
                    {
                        projectorRetryAt=Environment.TickCount64+8000;
                        if(retry)output.Start(screen,state.OutputColor,OutputBackground());
                        else output.Configure(screen,state.OutputColor,OutputBackground());
                    }
                    if(changed)ShowNotice(NoticeLevel.Info,T("Проектор снова доступен","Проєктор знову доступний"),
                        T("Выводите слайд вручную после проверки.","Виведіть слайд вручну після перевірки."));
                }
                lastDisplay=screen;outputDeviceLost=false;
            }
        }
        outputStatus.Text=OutputLabel();
    }
}
