// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using ServiceCenter;

static partial class Checks
{
    [STAThread]static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Exception? failure=null;
        app.Startup+=async(_,_)=>{
            try
            {
                if(args.Length>=2&&args[0]=="--live")await LiveTrial.Run(args[1],args[2..]);
                else if(args.Length==1&&args[0]=="--live-ui")await Interactive();
                else await Offline();
            }
            catch(Exception ex){failure=ex;}
            finally{PresentationLoader.CleanProfile();app.Shutdown();}
        };
        app.Run();
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("UPDATE 0.29.0 CHECKS PASSED");return 0;
    }
}
