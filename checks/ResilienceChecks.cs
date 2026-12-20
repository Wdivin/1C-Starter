using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Starter;
using static Starter.Paths;

static class ResilienceChecks
{
    sealed class Observe(Action<BackupStep> report):IProgress<BackupStep>
    {
        public void Report(BackupStep step)=>report(step);
    }

    static void Verify(bool ok,string text)
    {
        if(!ok)throw new InvalidOperationException(text);
        Console.WriteLine("PASS  "+text);
    }

    static (Base,BackupPlan) Sample(string name)
    {
        var source=Directory.CreateDirectory(Full(name)).FullName;
        File.WriteAllText(Path.Combine(source,"1Cv8.1CD"),"fixture");
        var plan=new BackupPlan{Format="ZIP",Template="snapshot",Keep=1,Folders=[name+"-backups"]};
        var b=new Base{Name=name,Folder=source,BackupPlans=[plan]};
        return (b,plan);
    }

    public static async Task Worker(string stage)
    {
        var (b,plan)=Sample("crash");
        Store.Save(new Library{Bases=[b]});
        await Backup.Save(b,new(),plan);
        File.WriteAllText(Path.Combine(b.Folder,"1Cv8.1CD"),"second attempt");
        await Backup.Save(b,new(),plan,new Observe(step=>{
            if(step.Title.StartsWith(stage,StringComparison.Ordinal))
            {
                Console.WriteLine(Root);
                Console.Out.Flush();
                Thread.Sleep(TimeSpan.FromSeconds(45));
                throw new TimeoutException("Test driver did not terminate fixture");
            }
        }));
    }

    static async Task Crash(string stage,bool published,bool committed)
    {
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe")){
            ArgumentList={"--crash-fixture",stage},UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using var child=Process.Start(info)!;
        string? dir;
        try {dir=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));}
        finally
        {
            if(!child.HasExited)child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        if(dir==null || Path.GetDirectoryName(dir)!=Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) ||
            !Path.GetFileName(dir).StartsWith("test-") || !Guid.TryParse(Path.GetFileName(dir)[5..],out _))
            throw new IOException("Unexpected worker directory");
        string previous=Root;
        try
        {
            Root=dir;
            var b=Store.Read(Store.FileName).Bases.Single();
            var plan=b.BackupPlans.Single();
            var folder=Full(plan.Folders[0]);
            var history=Backup.History(b);
            if(!published)
            {
                var partial=Directory.GetFiles(folder,"*.partial.zip").Single();
                var copy=Backup.NewBase(b,"restore","rejected","test");
                try {await Backup.CreateCopy(b,new(),copy,partial);throw new Exception("Temporary archive accepted");}
                catch(InvalidDataException e) when(e.Message.Contains("временный файл")){}
                Verify(!Directory.Exists(Full(copy.Folder)),"interrupted archive rejected before creating a new database");
            }
            if(history.Count!=2 || !File.Exists(Backup.Verified(history[1].Files.Single())) ||
                File.Exists(Path.Combine(folder,"snapshot_1.zip"))!=published)
                throw new IOException("Unexpected recovery result");
            if(committed)Backup.Verified(history[0].Files.Single());
            else if(history[0].Status!="Прервано" || history[0].Files.Count!=0 || !history[0].Error.Contains("snapshot_1.zip"))
                throw new IOException("Incomplete result trusted or missing");
            var file=Path.Combine(folder,"snapshot_1.zip");
            var before=published?File.ReadAllBytes(file):null;
            plan.Keep=0;
            await Backup.Save(b,new(),plan);
            var after=Backup.History(b);
            Verify(after.Count==3 && after.Select(r=>r.AttemptId).Distinct().Count()==3 &&
                File.Exists(Backup.Verified(after[0].Files.Single())) &&
                (!published || before!.SequenceEqual(File.ReadAllBytes(file))),
                "hard termination, restart, preserved files and history: "+stage);
        }
        finally {Root=previous;}
    }

    static async Task Network()
    {
        var (b,plan)=Sample("network");
        var raw=new byte[5*1024*1024];
        new Random(42).NextBytes(raw);
        File.WriteAllBytes(Path.Combine(b.Folder,"1Cv8.1CD"),raw);
        var file=(await Backup.Save(b,new(),plan)).Files.Single();
        var source=Backup.Verified(file);
        string path=Full("mirror.zip");
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        foreach(bool drop in new[]{true,false})
        {
            using var client=new TcpClient();
            client.ReceiveTimeout=10000;
            var accept=listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback,((IPEndPoint)listener.LocalEndpoint).Port);
            using var server=await accept;
            var send=Task.Run(async()=>{
                using var input=File.OpenRead(source);
                if(drop)
                {
                    var block=new byte[1024*1024];
                    input.ReadExactly(block);
                    await server.GetStream().WriteAsync(block);
                    server.LingerState=new LingerOption(true,0);
                    server.Close();
                }
                else
                {
                    await input.CopyToAsync(server.GetStream());
                    server.Client.Shutdown(SocketShutdown.Send);
                }
            });
            bool partial=false;
            IOException? failure=null;
            try {Backup.CopyFile(file,client.GetStream(),path,new Observe(step=>partial|=step.Percent is >0 and <100));}
            catch(IOException ex){failure=ex;}
            await send.WaitAsync(TimeSpan.FromSeconds(15));
            if(drop)
            {
                Console.WriteLine("Receive error: "+failure?.GetBaseException().Message);
                Verify(partial && failure!=null && !File.Exists(path) && !Directory.EnumerateFiles(Root,"mirror*.partial").Any() &&
                    File.Exists(Backup.Verified(file)),"loopback connection dropped mid-transfer, no final or partial mirror");
            }
            else Verify(failure==null && Backup.Verified(file with {Path=path})==path,"reconnected and verified real ZIP");
        }
    }

    static async Task Resume()
    {
        Schedules.TestDirectory=Full("resume");
        try
        {
            var slot=new DateTime(2026,12,21,23,58,0);
            foreach(bool catchUp in new[]{true,false})
            {
                var (b,plan)=Sample("resume-"+catchUp);
                var rule=new ScheduleRule{Since=slot.Date,Minute=1438,CatchUp=catchUp,Delay=5};
                var job=ScheduledJob.Create(b,plan,rule);
                Task<JobState?> Tick(DateTime now)=>Schedules.Run(job,b,plan,now,()=>new());
                var morning=slot.AddHours(9);
                var expected=catchUp?JobPhase.Done:JobPhase.Skipped;
                Verify(await Tick(slot.AddMinutes(-1))==null && (await Tick(morning))?.Phase==expected &&
                    await Tick(morning.AddSeconds(20))==null,"missed time across midnight, catch-up "+catchUp);
                var next=slot.AddDays(1);
                using(var held=File.OpenRead(Path.Combine(b.Folder,"1Cv8.1CD")))
                    Verify((await Tick(next))?.RetryAt==next.AddMinutes(5),"busy before sleep, retry crosses midnight");
                var woke=next.AddHours(9);
                var result=await Tick(woke);
                Verify(result?.Phase==expected && await Tick(woke.AddSeconds(20))==null &&
                    Backup.History(b).Count(x=>x.Files.Count!=0)==(catchUp?1:0),"overdue retry after sleep, catch-up "+catchUp);
                var delayed=slot.AddDays(6).AddHours(1);
                Verify((await Tick(delayed))?.Slot==slot.AddDays(6) && await Tick(delayed.AddDays(-1))==null &&
                    await Tick(delayed)==null,"only latest missed time and no duplicate on clock rollback");
                var last=slot.AddDays(7);
                using(var held=File.OpenRead(Path.Combine(b.Folder,"1Cv8.1CD")))
                    Verify((await Tick(last))?.Phase==JobPhase.Retry,"new time after clock rollback");
                Verify((await Tick(last.AddMinutes(6).AddSeconds(59)))?.Phase==JobPhase.Done,
                    "retry at 119 seconds late is allowed regardless of catch-up");
            }
        }
        finally {Schedules.TestDirectory=null;}
    }

    public static void ResumeInTray()
    {
        var app=new Application{Resources=new ResourceDictionary{Source=new Uri("/Starter;component/Style.xaml",UriKind.Relative)}};
        Updates.Source="";
        Schedules.TestDirectory=Full("tray-resume");
        var (b,plan)=Sample("asleep");
        var slot=DateTime.Now.AddHours(-4);
        var rule=new ScheduleRule{Since=slot.Date,Minute=slot.Hour*60+slot.Minute};
        var job=ScheduledJob.Create(b,plan,rule);
        var main=new Main(new Library{Bases=[b]});
        try
        {
            main.OpenAtStartup(StartMode.Tray);
            Schedules.Write([job]);
            // Deliver the same event used by Windows without sleeping the host.
            main.PowerChanged(main,new PowerModeChangedEventArgs(PowerModes.Suspend));
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Verify(Schedules.State(job)==null,"suspend does not start a backup");
            main.PowerChanged(main,new PowerModeChangedEventArgs(PowerModes.Resume));
            main.PowerChanged(main,new PowerModeChangedEventArgs(PowerModes.Resume));
            var until=DateTime.UtcNow.AddSeconds(8);
            while(DateTime.UtcNow<until && Schedules.State(job)?.Phase!=JobPhase.Done)
            {
                main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                Thread.Sleep(25);
            }
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            main.PowerChanged(main,new PowerModeChangedEventArgs(PowerModes.Resume));
            main.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Verify(!main.IsVisible && Schedules.State(job) is {Phase:JobPhase.Done,Attempts:1} &&
                File.Exists(Backup.Verified(Backup.History(b).Single().Files.Single())),
                "simulated Windows resume in tray, one verified ZIP after repeated notifications");
        }
        finally {main.ExitApplication();app.Shutdown();Schedules.TestDirectory=null;}
    }

    public static async Task Run()
    {
        await Crash("Архивация базы",false,false);
        await Crash("Проверка файла",true,false);
        await Crash("Проверка лимита",true,true);
        await Network();
        await Resume();
    }
}
