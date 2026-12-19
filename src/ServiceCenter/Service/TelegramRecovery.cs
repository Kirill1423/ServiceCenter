// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter;

public sealed partial class MainWindow
{
    long telegramRetryAt;
    int telegramFailures;
    bool retryingTelegram;
    void ResetTelegramRetry(){telegramRetryAt=0;telegramFailures=0;}
    void ScheduleTelegramRetry()
    {
        if(telegramClosing||closingWindow||!ServiceRunning)return;
        if(telegramFailures>=3)
        {
            ShowNotice(NoticeLevel.Warning,T("Проверьте Telegram","Перевірте Telegram"),
                T("Не удалось восстановить клиент.","Не вдалося відновити клієнт."),
                actionLabel:T("Настройки","Налаштування"),action:OpenTelegramSettings);
            return;
        }
        telegramRetryAt=Environment.TickCount64+(telegramFailures switch{0=>4000,1=>12000,_=>30000});
    }
    async void CheckTelegramRetry()
    {
        if(telegramRetryAt==0||retryingTelegram||unigramConnecting||telegramClosing||closingWindow||
           !ServiceRunning||Environment.TickCount64<telegramRetryAt)return;
        telegramRetryAt=0;
        if(unigramProcess!=null)return;
        retryingTelegram=true;telegramFailures++;
        try
        {
            await TelegramConnect();
            if(unigramProcess?.IsRunning==true)ResetTelegramRetry();
            else ScheduleTelegramRetry();
        }
        catch(Exception){ScheduleTelegramRetry();}
        finally{retryingTelegram=false;}
    }
}
