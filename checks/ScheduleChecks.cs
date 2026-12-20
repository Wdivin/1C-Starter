using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Starter;
using static Starter.Paths;

static class ScheduleChecks
{
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception(label);
        Console.WriteLine("OK  "+label);
    }
    static (Base,BackupPlan,ScheduledJob) Sample(DateTime now)
    {
        var plan=new BackupPlan{Name="Ночная",Format="ZIP",Keep=1,Folders=["Copies"]};
        var b=new Base{Name="Тест",Folder="Файловая",BackupPlans=[plan],SelectedPlan=plan.Id};
        Directory.CreateDirectory(Full(b.Folder));
        File.WriteAllText(Path.Combine(Full(b.Folder),"1Cv8.1CD"),"test database");
        var rule=new ScheduleRule{Minute=now.Hour*60+now.Minute,Since=now.Date.AddDays(-1),Retries=2,Delay=5};
        return (b,plan,ScheduledJob.Create(b,plan,rule));
    }

    public static async Task Run()
    {
        Schedules.TestDirectory=Full("schedule-tests");
        try
        {
            var now=new DateTime(2026,12,21,19,30,0);
            var (b,plan,job)=Sample(now);
            job.Rule.Days=2;
            Check(job.Rule.Slot(now.AddMinutes(-1))==null && job.Rule.Slot(now)==now &&
                job.Rule.Slot(now,true)==now.AddDays(7),"weekday boundary and next week");
            plan.Schedule=job.Rule;
            plan.ScheduleEdited=true;
            Schedules.Apply(b);
            Check(Schedules.Find(b,plan)?.Rule.Slot(now)==now &&
                !JsonSerializer.Serialize(b).Contains("ScheduleEdited"),"local opt-in stored outside portable list");
            Task<JobState?> Tick(DateTime at)=>Schedules.Run(job,b,plan,at,()=>new());
            Check(await Tick(now.AddMinutes(-1))==null,"no run before time");
            using(var open=File.Open(Path.Combine(Full(b.Folder),"1Cv8.1CD"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            {
                var first=await Tick(now);
                Check(first?.Phase==JobPhase.Retry && first.RetryAt==now.AddMinutes(5) && await Tick(now.AddMinutes(4))==null,"busy base and retry delay");
            }
            var done=await Tick(now.AddMinutes(5));
            Check(done?.Phase==JobPhase.Done && done.Attempts==2 && Backup.History(b).First().Files.Count==1,"retry creates one copy");
            var reloaded=Schedules.Find(b,plan)!;
            Check(await Schedules.Run(reloaded,b,plan,now.AddMinutes(6),()=>new())==null,"restart cannot duplicate a slot");
            var skipped=await Schedules.Run(job with {Rule=new ScheduleRule{Minute=1170,CatchUp=false}},b,plan,now.AddDays(7).AddHours(1),()=>new());
            Check(skipped?.Phase==JobPhase.Skipped,"skip missed time");
            Check((await Tick(now.AddDays(28).AddHours(4)))?.Phase==JobPhase.Done &&
                Backup.History(b).Count(x=>x.Files.Count>0)==1,"latest missed run only, shared retention limit");
            Check((await Schedules.Run(job,b,plan,now.AddDays(35),()=>null))?.Phase==JobPhase.Locked &&
                await Tick(now.AddDays(35))==null,"vault wait is recorded once");
            Check((await Schedules.Run(job,b,plan,now.AddDays(35),()=>new(),true))?.Phase==JobPhase.Done,"retry after unlock");
            var partial=Clone(plan);
            partial.Folders.Add("no-folder");
            File.WriteAllText(Full("no-folder"),"blocked");
            string prior=Backup.Verified(Backup.History(b).First().Files[0]);
            var bad=ScheduledJob.Create(b,partial,job.Rule);
            Check((await Schedules.Run(bad,b,partial,now.AddDays(42),()=>new()))?.Phase==JobPhase.Failed &&
                File.Exists(prior) && Backup.History(b).First().Status=="Частично","partial backup does not rotate");
            var changed=Clone(b);changed.Folder="unrelated";
            Check(!job.Matches(changed,plan),"connection change pauses schedule");
            var remote=new Base{Name="Server",Server="test",Catalog="db",Remote=true,Cipher="cipher",Platform=Full(@"fixture\1cv8.exe")};
            Directory.CreateDirectory(Full("fixture"));
            File.WriteAllText(remote.Platform,"test client");
            var dt=new BackupPlan();
            var auth=ScheduledJob.Create(remote,dt,job.Rule);
            Check(auth.LoginFor(remote,dt,null)==null,"no implicit offline login");
            var granted=auth.Permit(remote,new Login{Name="task-user",Password="sample-test-pass"});
            Check(granted.LoginFor(remote,dt,null)?.Designer.Name=="task-user" &&
                !JsonSerializer.Serialize(granted).Contains("sample-test-pass"),"DPAPI designer permission");
            remote.Cipher="new cipher";
            Check(granted.LoginFor(remote,dt,null)==null,"stale DPAPI permission rejected");
            var locked=Path.Combine(Schedules.DirectoryName,"run-"+Schedules.Hash(b.Key.ToUpperInvariant())+".lock");
            using(var active=File.Open(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Check(await Tick(now.AddDays(49))==null,"concurrent run rejected");
            Schedules.Record(job,new JobState(now.AddDays(49),JobPhase.Running,1));
            Check((await Tick(now.AddDays(49)))?.Phase==JobPhase.Failed && await Tick(now.AddDays(49))==null,"interrupted slot reported without duplicate");
            plan.Schedule=null;
            plan.ScheduleEdited=true;
            Schedules.Apply(b);
            Check(Schedules.Jobs().Count==0,"schedule disabled");
        }
        finally {Schedules.TestDirectory=null;}
    }

    public static void TrayTest()
    {
        Root=Path.Combine(AppContext.BaseDirectory,"tray-job-"+Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
        Schedules.TestDirectory=Full("LocalSchedule");
        Updates.Source="";
        var plan=new BackupPlan{Format="DT",Name="Задание 8.5",Folders=["Копии"]};
        var b=new Base{Name="Тест трея",Folder="База",Version="8.5",BackupPlans=[plan],SelectedPlan=plan.Id};
        Directory.CreateDirectory(Full(b.Folder));
        Backup.CreateEmpty(b).GetAwaiter().GetResult();
        var before=ConfigReader.Read(b,new(),default).GetAwaiter().GetResult();
        var now=DateTime.Now;
        var job=ScheduledJob.Create(b,plan,new ScheduleRule{Since=now.AddHours(-1),Minute=now.Hour*60+now.Minute});
        Store.Save(new Library{Bases=[b]});
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        var main=new Main(Store.Read(Store.FileName));
        Schedules.Write([job]);
        main.OpenAtStartup(StartMode.Tray);
        Check(!main.IsVisible && main.TrayVisible,"started directly in tray");
        var loop=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=(_,_)=>{
            var state=Schedules.State(job);
            if(state!=null && state.Phase!=JobPhase.Running || DateTime.Now-now>TimeSpan.FromSeconds(90))loop.Continue=false;
        };
        timer.Start();
        Dispatcher.PushFrame(loop);
        timer.Stop();
        Check(Schedules.State(job)?.Phase==JobPhase.Done,"timed DT in tray");
        var entry=Backup.History(b).Single();
        var copy=Backup.NewBase(b,"Проверка восстановления","Восстановление","Тест");
        // The tray can install a UI synchronization context even without a visible WPF window.
        var after=Task.Run(async()=>{
            await Backup.CreateCopy(b,new(),copy,Backup.Verified(entry.Files.Single()));
            return await ConfigReader.Read(copy,new(),default);
        }).GetAwaiter().GetResult();
        Check(before==after,"8.5 scheduled DT restore and configuration check");
        main.ExitApplication();
        app.Shutdown();
    }

    public static void WindowsTest(string published,bool timed=false)
    {
        Root=Path.Combine(AppContext.BaseDirectory,"job-"+Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
        File.Copy(Path.GetFullPath(published),Full("Starter.exe"));
        var (b,plan,job)=Sample(DateTime.Now.AddMinutes(timed?1:-1).AddSeconds(timed?18:0));
        if(timed)
        {
            job.Rule.Delay=1;
            job.Rule.Retries=1;
            Console.WriteLine("Wait for Windows trigger at "+job.Rule.Time);
        }
        Store.Save(new Library{Bases=[b]});
        Schedules.Write([job]);
        Console.WriteLine("Temporary task "+WindowsSchedule.Name);
        try
        {
            WindowsSchedule.Configure([job],true);
            Check(WindowsSchedule.Registered(),"Windows task registered");
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
            service.Connect();
            dynamic task=service.GetFolder("\\").GetTask(WindowsSchedule.Name);
            if(timed)
            {
                using var busy=File.Open(Path.Combine(Full(b.Folder),"1Cv8.1CD"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                for(int i=0;i<220 && Schedules.State(job)?.Phase!=JobPhase.Retry;i++)Thread.Sleep(500);
                Check(Schedules.State(job)?.Phase==JobPhase.Retry,"actual time trigger, busy file queued for retry");
            }
            else task.Run(null);
            for(int i=0;i<(timed?330:100) && Schedules.State(job)?.Phase!=JobPhase.Done;i++)Thread.Sleep(300);
            var state=Schedules.State(job);
            Check(state?.Phase==JobPhase.Done,"closed Starter backup: "+state?.Message);
            var history=Backup.History(b);
            Check(history.Count==(timed?2:1) && (!timed || history.Last().Status=="Повтор") &&
                File.Exists(Backup.Verified(history.Single(h=>h.Error=="").Files.Single())),"scheduled archive verification");
            using var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Full("Starter.exe")){ArgumentList={"--scheduled"}})!;
            Check(proc.WaitForExit(15000) && proc.ExitCode==0 && Backup.History(b).Count==history.Count,"repeat invocation does not duplicate copy");
        }
        finally
        {
            WindowsSchedule.Configure([],false);
            Check(!WindowsSchedule.Registered() && !WindowsSchedule.Enabled,"temporary task removed");
        }
    }
}
