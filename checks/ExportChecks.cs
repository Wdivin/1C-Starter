using System.Diagnostics;
using System.IO;
using Starter;
using static Starter.Paths;

sealed class ExportMonitor:IProgress<BackupStep>,IDisposable
{
    readonly Stopwatch watch=Stopwatch.StartNew();
    volatile ExportWait? current;
    ExportWait? requested;
    long requestTime;
    public ExportMonitor()=>Console.CancelKeyPress+=Cancel;
    public void Dispose()=>Console.CancelKeyPress-=Cancel;
    public void Report(BackupStep step)
    {
        current=step.Export;
        if(step.Percent==null)Console.WriteLine($"[{watch.Elapsed:hh\\:mm\\:ss}] {step.Title}");
    }
    void Cancel(object? sender,ConsoleCancelEventArgs e)
    {
        e.Cancel=true;
        var export=current;
        if(export?.Active!=true){Console.WriteLine("На этом этапе прерывание отключено.");return;}
        if(requested==export && Environment.TickCount64-requestTime<10000)
        {
            export.RequestStop();
            return;
        }
        requested=export;
        requestTime=Environment.TickCount64;
        Console.WriteLine("Для завершения процесса выгрузки и удаления неполного файла повторите Ctrl+C в течение 10 секунд.");
    }
}

static class ExportChecks
{
    sealed class Steps(Action<BackupStep> report):IProgress<BackupStep>
    {
        public void Report(BackupStep step)=>report(step);
    }

    public static async Task Run()
    {
        string file=Full("fixture.partial.dt");
        File.WriteAllBytes(file,[]);
        if(!ExportWait.Size(file).Contains("ещё не записаны"))throw new Exception("Empty export incorrectly reported");
        File.WriteAllBytes(file,new byte[4096]);
        if(!ExportWait.Size(file).Contains("Записано"))throw new Exception("Growing export incorrectly reported");
        foreach(bool stop in new[]{false,true})
        {
            var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,ArgumentList={"--wait-fixture"}
            };
            using var child=Process.Start(info)!;
            var export=new ExportWait();
            bool notified=false,aborted=false;
            try
            {
                await export.Wait(child,file,new Steps(step=>{
                    if(step.Export!=export || notified)return;
                    notified=true;
                    if(stop)export.RequestStop();
                    else child.StandardInput.Close();
                })).WaitAsync(TimeSpan.FromSeconds(20));
            }
            catch(ExportCancelledException){aborted=true;}
            finally {if(!child.HasExited)child.Kill();}
            if(!notified || aborted!=stop || export.Active || export.RequestStop() || !child.HasExited || !stop && child.ExitCode!=0)
                throw new Exception("Export completion or cancellation failed");
        }
        Console.WriteLine("OK  empty then growing export, process exit, confirmed cancellation, late request ignored");

        var source=Directory.CreateDirectory(Full("cancel-db")).FullName;
        File.WriteAllText(Path.Combine(source,"1Cv8.1CD"),"original");
        var b=new Base{Name="cancel",Folder=source,Platform=Path.Combine(source,"1cv8.exe")};
        File.WriteAllBytes(b.Platform,[]);
        var plan=new BackupPlan{Format="ZIP",Folders=["cancel-folder","unused-mirror"],Keep=1};
        var old=await Backup.Save(b,new(),plan);
        plan.Format="DT";
        int attempts=0;
        try
        {
            await Backup.Save(b,new(),plan,new Steps(_=>{attempts++;throw new ExportCancelledException();}));
            throw new Exception("Cancelled export succeeded");
        }
        catch(ExportCancelledException){}
        var history=Backup.History(b);
        if(attempts!=1 || history.Count!=2 || history[0].Status!="Отменено" || history[0].Files.Count!=0)
            throw new Exception("Cancellation record or mirror retry");
        foreach(var saved in old.Files)Backup.Verified(saved);
        Console.WriteLine("OK  cancellation recorded without rotation or second export");
    }
}
