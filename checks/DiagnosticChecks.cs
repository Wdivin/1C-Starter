using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class DiagnosticChecks
{
    static void Check(bool ok,string text)
    {
        if(!ok)throw new Exception(text);
        Console.WriteLine("OK  "+text);
    }

    static async Task Background()
    {
        var pool=new PathProbe(1);
        using var release=new ManualResetEventSlim(false);
        using var started=new ManualResetEventSlim(false);
        var stalled=pool.Read(()=>{started.Set();release.Wait(3500);return 1;},300);
        Check(started.Wait(1000),"background read started");
        try {await stalled;throw new Exception("No timeout");}
        catch(TimeoutException){}
        try {await pool.Read(()=>2,100);throw new Exception("Lost bound on stalled reads");}
        catch(TimeoutException){}
        release.Set();
        Check(await pool.Read(()=>3)==3,"timeouts keep their slot and recover");
        var unc=@"\\localhost\StarterMissing-"+Guid.NewGuid().ToString("N");
        var scan=await Task.Run(()=>PlatformCatalog.Scan([unc],[],[])).WaitAsync(TimeSpan.FromSeconds(9));
        Check(scan.Clients.Count==0 && scan.Sources.Single().Path==unc,"missing loopback share handled");
        var archive=new ArchiveTool(Path.Combine(AppContext.BaseDirectory,"Checks.exe"));
        var elapsed=Stopwatch.StartNew();
        try
        {
            await archive.Run(["--idle-archive"],send:stream=>stream.WriteAsync(new byte[1024*1024],0,1024*1024),
                idleLimit:TimeSpan.FromMilliseconds(700));
            throw new Exception("Stalled archiver accepted");
        }
        catch(IOException ex){Check(ex.Message.Contains("не отвечает") && elapsed.Elapsed.TotalSeconds<8,"stalled pipe terminated");}
        await archive.Run(["--active-archive"],idleLimit:TimeSpan.FromMilliseconds(700));
        Check(true,"active child survives a long operation");
    }

    public static void Restart(string older)
    {
        var installed=Full("Starter.exe");
        File.Copy(older,installed);
        string Hash(string path)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        var original=Hash(installed);
        var version=Version.Parse(FileVersionInfo.GetVersionInfo(installed).FileVersion!);
        var source=Path.GetFullPath(@"..\..\..\..\Releases",AppContext.BaseDirectory);
        Updates.Source=source;
        Check(Updates.Check(version),"stage signed fixture");
        var staged=Updates.Pending!;
        var expected=Hash(staged);
        Updates.Source="";
        Store.Save(new Library{Bases=[new Base{Name="Пример",Folder="Sample",Favorite=true}]});
        var profile=Hash(Store.FileName);
        Check(Updates.Apply(staged,false)==null && Hash(installed)==expected,"ordinary exit does not restart");
        File.Copy(older,installed,true);
        using var child=Updates.Apply(staged,true)??throw new Exception("No restarted process");
        CloseFixture(child);
        Check(Hash(installed)==expected && Hash(installed+".previous")==original &&
            Hash(Store.FileName)==profile,"restart keeps profile and previous executable");
        // Successful starts from 0.9.5 remove the staging directory. Stage a second
        // verified copy before testing the installer's same-version guard.
        Updates.Source=source;
        Check(Updates.Check(version),"stage duplicate signed fixture");
        Updates.Source="";
        Check(Updates.Apply(staged,true)==null && Hash(installed+".previous")==original,
            "same version does not restart twice or replace the backup");
    }

    internal static void CloseFixture(Process child)
    {
        child.WaitForInputIdle(15000);
        AutomationElement? exit=null;
        for(int i=0;i<75 && exit==null;i++)
        {
            Thread.Sleep(200);
            child.Refresh();
            if(child.MainWindowHandle==IntPtr.Zero)continue;
            var window=AutomationElement.FromHandle(child.MainWindowHandle);
            exit=window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"Exit"));
        }
        Check(exit!=null && exit.Current.ProcessId==child.Id,"visible updated window "+child.MainWindowTitle);
        ((InvokePattern)exit!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Check(child.WaitForExit(10000),"test instance closed");
    }

    public static void Run()
    {
        Background().GetAwaiter().GetResult();
        Updates.Source="";
        var plan=new BackupPlan{Name="Ночная копия",Format="ZIP"};
        var b=new Base{Name="Торговля",Folder=@"Базы\Недоступная",Group="Филиалы",Favorite=true,BackupPlans=[plan]};
        var server=new Base{Name="Склад",Remote=true,Server="demo.invalid",Catalog="private_catalog",Group="Филиалы",Version="8.5"};
        var list=new Library{Bases=[b,server],Groups=["Филиалы"]};
        var job=ScheduledJob.Create(b,plan,new ScheduleRule{Since=DateTime.Today.AddDays(1)});
        Schedules.Write([job]);
        ScheduleHistory.Record(job,new(DateTime.Now.AddDays(-1),JobPhase.Skipped,0,Message:"Пропущено по настройке расписания."));
        ScheduleHistory.Record(job,new(DateTime.Now.AddHours(-1),JobPhase.Failed,1,Message:"Не удалось записать второй экземпляр копии."));
        b.Version="8.5.1";
        Check(ScheduleHistory.Reconcile(list,[job])==1 && ScheduleHistory.Reconcile(list,[job])==0,"pause recorded once");
        Check(ScheduleHistory.Recent(1).Length==3 && ScheduleHistory.Recent(30).Length==3,"events retained");
        Schedules.Alert("First error");Schedules.Alert("Second error");
        var notice=File.ReadAllText(Schedules.Notice);
        Check(notice.Contains("First error") && notice.Contains("Second error"),"both hidden notifications retained");
        File.Delete(Schedules.Notice);
        var secret=Clone(list);
        secret.Bases[0].Description="personal-note";
        secret.Bases[0].Platform=@"C:\Private\user\1cv8.exe";
        var report=DiagnosticReport.Create(secret,new([new Platform(new Version(8,5,1,10),"x64","secret path"){Source="personal-note",Thick=true}],[]),DateTime.Now);
        Check(new[]{"Склад","Торговля","demo.invalid","private_catalog","Недоступная","Филиалы","personal-note","Private","secret path","Ночная копия","второй экземпляр"}.All(x=>!report.Contains(x)) &&
            report.Contains("8.5.1.10") && report.Contains("Приостановлено: 1"),"report uses only allowed fields");
        Store.Save(list);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown,
            Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        GuideWindow.Register();
        var main=new Main(list){Width=870,Height=455};
        main.Show();
        main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(!main.UpdateReady.IsVisible,"no permanent update button");
        main.ShowUpdate(new Version(0,9,1));
        ((FrameworkElement)main.Content).Margin=new Thickness(0);
        main.UpdateLayout();
        TreeChecks.Render((FrameworkElement)main.Content,"update-header");
        Check(main.UpdateReady.IsVisible && main.UpdateReady.ActualWidth<main.ActualWidth/2,"compact header");
        void Inspect(Action open,string title,string image,Action<Window>? inspect=null,bool accept=false)
        {
            Exception? failure=null;
            bool shown=false;
            main.Dispatcher.InvokeAsync(()=>{
                var w=app.Windows.OfType<Window>().FirstOrDefault(x=>x!=main);
                try
                {
                    if(w==null || w.Title!=title)throw new Exception("Dialog missing: "+title);
                    shown=true;
                    inspect?.Invoke(w);
                    DialogChecks.Render(w,image);
                    if(accept)w.DialogResult=true;
                }
                catch(Exception ex){failure=ex;}
                finally {if(w?.IsVisible==true)w.Close();}
            },DispatcherPriority.ApplicationIdle);
            open();
            if(failure!=null)throw failure;
            Check(shown,title);
        }
        Inspect(main.ScheduleOverview,"Расписание копий","events",w=>{
            var bar=(DockPanel)((Border)((DockPanel)w.Content).Children[0]).Child;
            var selector=bar.Children.OfType<ComboBox>().Single();
            selector.SelectedIndex=2;
            w.UpdateLayout();
            var grid=((DockPanel)((DockPanel)w.Content).Children[1]).Children.OfType<Grid>().Single();
            Check(grid.Children.OfType<ListView>().Single(x=>x.IsVisible).Items.Count==3,"event view, 7 days");
            selector.SelectedIndex=0;
            Check(grid.Children.OfType<ListView>().Single(x=>x.IsVisible).Items.Count==1,"return to active jobs");
            selector.SelectedIndex=3;
        });
        Inspect(main.ShowReport,"Диагностический отчёт","diagnostics");
        var local=Path.GetFullPath(@"..\..\..\..\Releases",AppContext.BaseDirectory);
        if(File.Exists(Path.Combine(local,"release.json")))
        {
            // Stage a previously signed fixture. Checks never calls the installer.
            Updates.Source=local;
            Check(Updates.Check(new Version(0,0,0,0)),"stage local fixture");
            main.ShowUpdate(Updates.ReadyVersion);
            void Click()=>main.UpdateReady.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Inspect(Click,"Обновление стартера","restart-confirm");
            Check(!main.RestartAfterUpdate && main.IsVisible && main.UpdateReady.IsVisible,"cancel keeps the pending update");
            Inspect(Click,"Обновление стартера","restart-confirm",accept:true);
            Check(main.RestartAfterUpdate && !main.TrayVisible,"confirmed restart requests real exit");
            Updates.Source="";
        }
        else main.ExitApplication();
        app.Shutdown();
    }
}
