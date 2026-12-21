using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class ForegroundChecks
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    static void Pump(int ms)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    public static void Run(string branch)
    {
        Schedules.TestDirectory=Full("schedule");
        Updates.Source="";
        Atomic(Path.Combine(Data,"minimize-after-launch.txt"),"on");
        var (b,title,_)=Test85.CreateMarked(branch);
        var list=new Library{Bases=[b]};
        Store.Save(list);
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var main=new Main(list);
        main.Show();
        Pump(300);
        var handle=new WindowInteropHelper(main).Handle;
        void Request(string caption,Action run)
        {
            // An actual input event is required for Windows foreground activation.
            // Keep this control separate from the starter, which must still be hidden.
            var button=new Button{Content=caption,Margin=new Thickness(12)};
            var probe=new Window{Title="Проверка трея "+branch,Width=290,Height=106,
                Left=40,Top=45,ShowActivated=false,Content=button,ResizeMode=ResizeMode.NoResize};
            bool clicked=false;
            button.Click+=(_,_)=>clicked=true;
            probe.Show();
            try
            {
                Console.WriteLine("Awaiting input: "+caption);
                var wait=Stopwatch.StartNew();
                while(!clicked && probe.IsVisible && wait.Elapsed<TimeSpan.FromSeconds(100))Pump(40);
                if(!clicked)throw new TimeoutException("No tray command received");
                run();
            }
            finally {probe.Close();}
        }
        bool Restore(string phase)
        {
            main.ShowFromTray();
            Pump(450);
            bool top=GetForegroundWindow()==handle;
            bool ok=main.IsVisible && !IsIconic(handle) && top && main.IsActive && main.Bases.IsKeyboardFocusWithin && !main.Topmost;
            GetWindowThreadProcessId(GetForegroundWindow(),out var activePid);
            Console.WriteLine($"{phase}: visible={main.IsVisible}, iconic={IsIconic(handle)}, foreground={top}, foregroundPID={activePid}, active={main.IsActive}, listFocus={main.Bases.IsKeyboardFocusWithin}, topmost={main.Topmost}");
            return ok;
        }
        bool designer=branch=="8.3";
        var info=Launch.Build(b,new(),designer);
        Console.WriteLine($"Testing {info.FileName} {info.ArgumentList[0]}, isolated base {title}");
        Process? client=null;
        bool earlyOk=false,loaded=false,finalOk=false;
        try
        {
            Request("Запустить 1С и вернуть стартер",()=>{
                var launch=main.StartSession(b,info);
                while(!launch.IsCompleted)Pump(20);
                client=Process.GetProcessById(launch.GetAwaiter().GetResult());
                Pump(150);
                if(main.IsVisible || !main.TrayVisible || Store.Read(Store.FileName).Bases.Single().LastUsed==null)
                    throw new Exception("Automatic minimize failed");
                Console.WriteLine($"OK  starter in tray, 1C PID {client.Id}, ready before early restore: {client.MainWindowTitle.Contains(title)}");
                earlyOk=Restore("During startup");
                main.WindowState=WindowState.Minimized;
            });
            var clock=Stopwatch.StartNew();
            while(clock.Elapsed<TimeSpan.FromSeconds(60) && client!=null && !client.HasExited)
            {
                client.Refresh();
                bool ready=client.MainWindowTitle.Contains(title,StringComparison.OrdinalIgnoreCase);
                if(ready)
                {
                    loaded=true;
                    Pump(650);
                    GetWindowThreadProcessId(GetForegroundWindow(),out uint active);
                    Console.WriteLine($"OK  unique 1C window ready, client foreground before restore={active==client.Id}");
                    Request("Открыть стартер",()=>finalOk=Restore("After startup"));
                    break;
                }
                Pump(100);
            }
        }
        finally
        {
            client?.Refresh();
            if(client!=null && !client.HasExited && client.MainWindowHandle!=0)
            {
                client.CloseMainWindow();
                if(!client.WaitForExit(10000))Console.WriteLine($"Check test client PID {client.Id}");
            }
            client?.Dispose();
            main.ExitApplication();
            app.Shutdown();
        }
        if(!loaded || !finalOk || !earlyOk)throw new Exception("Foreground check failed");
        Console.WriteLine("PASS  "+branch+" auto-minimize and foreground restore");
    }
}
