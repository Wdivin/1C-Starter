using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Diagnostics;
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
            Check(Startup.ForLaunch(false)==(mode==StartMode.Tray?StartMode.Normal:mode),"manual launch always visible "+mode);
            Check(Startup.ForLaunch(true)==mode,"logon mode "+mode);
            var main=new Main(new Library());
            main.OpenAtStartup(Startup.ForLaunch(true));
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
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Check(!main.IsVisible && main.TrayVisible,"window close hides to tray "+mode);
            main.ShowFromTray();
            Check(main.IsVisible && main.WindowState==expected,"restore after window close "+mode);
            main.Exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!main.TrayVisible,"icon disposed on exit");
        }
        var hidden=new Main(new Library());
        hidden.OpenAtStartup(StartMode.Tray);
        var menu=hidden.RebuildTray();
        menu.Items[menu.Items.Count-1].PerformClick();
        hidden.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(!hidden.TrayVisible,"tray Exit before first show");
        LaunchSettings();
        app.Shutdown();
    }

    static void LaunchSettings()
    {
        var item=new Base{Name="Launch",Remote=true,Server="demo.invalid",Catalog="test"};
        var data=new Library{Bases=[item]};
        Store.Save(data);
        var window=new Main(data);
        window.Show();
        void Pump()=>window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        void Configure(bool toTray,bool enabled)
        {
            var service=window.Menus.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="Сервис");
            bool saved=false;
            window.Dispatcher.InvokeAsync(()=>{
                var settings=Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="Настройки");
                var panel=(DockPanel)settings.Content;
                var body=(StackPanel)((ScrollViewer)panel.Children[1]).Content;
                var boxes=body.Children.OfType<CheckBox>();
                boxes.Single(c=>(string)c.Content=="При сворачивании убирать окно в трей").IsChecked=toTray;
                boxes.Single(c=>(string)c.Content=="Сворачивать после запуска базы").IsChecked=enabled;
                var footer=(DockPanel)((Border)panel.Children[0]).Child;
                var buttons=footer.Children.OfType<StackPanel>().Single();
                var apply=buttons.Children.OfType<Button>().Single(b=>b.IsDefault);
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                saved=settings.DialogResult==true;
            },DispatcherPriority.ApplicationIdle);
            service.Items.OfType<MenuItem>().Single(i=>(string)i.Header=="Настройки…")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(saved,"minimize settings saved");
        }
        void Launch()
        {
            var task=window.StartSession(item,new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe")){
                ArgumentList={"--launch-fixture"},UseShellExecute=false,CreateNoWindow=true});
            while(!task.IsCompleted){Pump();Thread.Sleep(10);}
            task.GetAwaiter().GetResult();
            Pump();
        }
        Launch();
        Check(window.IsVisible && window.WindowState==WindowState.Normal,"after-launch minimize off by default");
        Configure(false,true);
        try
        {
            var failed=window.StartSession(item,new ProcessStartInfo(Full("missing-client.exe")){UseShellExecute=false});
            while(!failed.IsCompleted){Pump();Thread.Sleep(10);}
            failed.GetAwaiter().GetResult();
            throw new Exception("Missing client accepted");
        }
        catch(InvalidOperationException e) when(e.InnerException is System.ComponentModel.Win32Exception){}
        Pump();
        Check(window.IsVisible && window.WindowState==WindowState.Normal,"failed launch leaves starter visible");
        Launch();
        Check(window.IsVisible && window.WindowState==WindowState.Minimized,"launch minimizes to taskbar");
        window.ShowFromTray();
        window.Close();
        Pump();
        Check(!window.IsVisible && window.TrayVisible,"close hides even when ordinary minimize keeps taskbar");
        window.ShowFromTray();
        Configure(true,true);
        window.ExitApplication();
        window=new Main(Store.Read(Store.FileName));
        window.Show();
        Launch();
        Check(!window.IsVisible && window.TrayVisible,"launch minimizes to tray after restart");
        window.ShowFromTray();
        Configure(true,false);
        Launch();
        Check(window.IsVisible && window.WindowState==WindowState.Normal,"disable after-launch minimize");
        window.ExitApplication();
    }
}
