using System.IO;
using System.Windows;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class StartupChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("OK  "+message);
    }

    public static void Run()
    {
        Updates.Source="";
        Schedules.TestDirectory=Full("schedule");
        var shortcut=new LogonShortcut(Full("Тест ярлыка"),Environment.ProcessPath!);
        Check(!shortcut.Enabled && Startup.Mode==StartMode.Normal,"defaults, no real startup folder");
        shortcut.Set(true);
        Check(shortcut.Enabled,"current EXE and logon argument in test shortcut");
        shortcut.Set(false);
        Check(!File.Exists(shortcut.Link),"test shortcut removed");
        using(var marker=new EventWaitHandle(false,EventResetMode.ManualReset,WindowsSchedule.RunningMarker))
        {
            using var held=Starter.Program.OpenLock(false);
            var waiting=Task.Run(()=>Starter.Program.OpenLock(true));
            Check(!waiting.Wait(800),"logon waits for a scheduled backup");
            held!.Dispose();
            using var acquired=waiting.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            Check(acquired!=null,"logon proceeds when scheduled backup releases the list");
        }
        using(var held=Starter.Program.OpenLock(false))
            Check(Starter.Program.OpenLock(true)==null,"logon does not duplicate an active session");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        foreach(var mode in new[]{StartMode.Tray,StartMode.Normal,StartMode.Maximized})
        {
            Startup.Mode=mode;
            var main=new Main(new Library());
            main.OpenAtStartup(Startup.Mode);
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Check(main.TrayVisible && main.IsVisible==(mode!=StartMode.Tray),"tray and visibility "+mode);
            if(mode==StartMode.Tray)
            {
                Startup.Listen(main);
                Check(Startup.ActivateRunning(),"second launch signals hidden instance");
                var until=DateTime.UtcNow.AddSeconds(4);
                while(!main.IsVisible && DateTime.UtcNow<until)
                {
                    Thread.Sleep(10);
                    main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                }
            }
            var expected=mode==StartMode.Maximized?WindowState.Maximized:WindowState.Normal;
            Check(main.IsVisible && main.WindowState==expected && main.Icon!=null,"window icon and initial state "+mode);
            main.WindowState=WindowState.Minimized;
            Check(!main.IsVisible && main.TrayVisible,"minimize to persistent tray");
            main.ShowFromTray();
            Check(main.WindowState==expected && main.TrayVisible,"restore previous size "+mode);
            main.Close();
            Check(!main.TrayVisible,"icon disposed on exit");
        }
        var hidden=new Main(new Library());
        hidden.OpenAtStartup(StartMode.Tray);
        hidden.Close();
        Check(!hidden.TrayVisible,"exit before first show");
        app.Shutdown();
    }
}
