using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Starter;

static class WindowsSchedule
{
    internal static string Name=>"1C-Starter-"+Schedules.Instance;
    // Exists only while a hidden scheduler for this copy owns or is opening the list.
    internal static string RunningMarker=>@"Local\"+Name+"-Scheduled";
    internal static bool Running
    {
        get
        {
            if(!EventWaitHandle.TryOpenExisting(RunningMarker,out var marker))return false;
            marker.Dispose();
            return true;
        }
    }
    internal static bool Enabled=>File.Exists(Schedules.EnabledFile);
    // Test runs point Root at a separate copy. In the app keep the real EXE name.
    static string Executable=>Environment.ProcessPath is {} path &&
        string.Equals(Path.GetDirectoryName(path),Path.TrimEndingDirectorySeparator(Root),StringComparison.OrdinalIgnoreCase) &&
        Updates.IsStarter(path)?path:Full("Starter.exe");
    static dynamic RootFolder()
    {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        service.Connect();
        return service;
    }
    public static bool Registered()
    {
        try
        {
            dynamic folder=RootFolder().GetFolder("\\");
            dynamic task=folder.GetTask(Name);
            return task.Enabled && string.Equals((string)task.Definition.Actions[1].Path,Executable,
                StringComparison.OrdinalIgnoreCase);
        }
        catch(COMException){return false;}
        catch(FileNotFoundException){return false;}
    }
    public static void Configure(List<ScheduledJob> jobs,bool enable)
    {
        if(!enable)File.Delete(Schedules.EnabledFile);
        dynamic service=RootFolder();
        dynamic folder=service.GetFolder("\\");
        if(!enable)
        {
            try {folder.DeleteTask(Name,0);}
            catch(FileNotFoundException){}
            catch(COMException ex) when(ex.HResult==unchecked((int)0x80070002)){}
            return;
        }
        if(jobs.Count==0)throw new InvalidOperationException("Сначала задайте расписание хотя бы одному сценарию.");
        string exe=Executable;
        if(!File.Exists(exe))
            throw new InvalidOperationException("Планировщик подключается из Starter.exe.");
        using var identity=WindowsIdentity.GetCurrent();
        string user=identity.Name;
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Description="Резервное копирование 1С по расписанию · "+Root;
        task.Principal.UserId=user;
        task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel=0;
        task.Settings.MultipleInstances=2; // ignore new instance
        task.Settings.StartWhenAvailable=true;
        task.Settings.DisallowStartIfOnBatteries=false;
        task.Settings.StopIfGoingOnBatteries=false;
        task.Settings.ExecutionTimeLimit="PT0S";
        dynamic action=task.Actions.Create(0);
        action.Path=exe;
        action.Arguments="--scheduled";
        action.WorkingDirectory=Root;
        dynamic logon=task.Triggers.Create(9);
        logon.UserId=user;
        var groups=jobs.GroupBy(j=>(j.Rule.Minute,j.Rule.Delay,j.Rule.Retries)).ToArray();
        if(groups.Length>47)throw new InvalidOperationException("Слишком много разных времён запуска для одного задания Windows.");
        foreach(var group in groups)
        {
            dynamic weekly=task.Triggers.Create(3);
            weekly.StartBoundary=DateTime.Today.AddDays(-7).AddMinutes(group.Key.Minute).ToString("yyyy-MM-dd'T'HH:mm:ss");
            weekly.DaysOfWeek=(short)group.Aggregate(0,(bits,x)=>bits|x.Rule.Days);
            weekly.WeeksInterval=(short)1;
            if(group.Key.Retries>0)
            {
                // Allow a late start or wake-up to make up missed retries.
                weekly.Repetition.Duration=$"PT{group.Key.Delay*(group.Key.Retries+1)+1}M";
                weekly.Repetition.Interval=$"PT{group.Key.Delay}M";
                weekly.Repetition.StopAtDurationEnd=false;
            }
        }
        folder.RegisterTaskDefinition(Name,task,6,user,null,3,null);
        Atomic(Schedules.EnabledFile,"enabled");
    }

    public static int RunHidden()
    {
        if(!Enabled || !File.Exists(Store.FileName))return 0;
        using var marker=new EventWaitHandle(false,EventResetMode.ManualReset,RunningMarker);
        FileStream session;
        try {session=File.Open(Path.Combine(Data,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException ex) when(Schedules.IsBusy(ex)){return 0;}
        using var held=session;
        var list=Store.Read(Store.FileName);
        int exit=0;
        var pending=Schedules.Jobs();
        try
        {
            int paused=ScheduleHistory.Reconcile(list,pending);
            if(paused>0)Schedules.Alert($"Приостановлено заданий: {paused}. Проверьте настройки.");
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {Schedules.Alert("Журнал расписаний недоступен.");}
        bool attempted;
        do
        {
            attempted=false;
            foreach(var job in pending.ToArray())
            {
                if(!Enabled)return exit;
                var b=list.Bases.Find(x=>x.Id==job.BaseId);
                var p=b?.BackupPlans.Find(x=>x.Id==job.PlanId);
                if(b==null || p==null || !job.Matches(b,p))continue;
                var state=Schedules.Run(job,b,p,DateTime.Now,()=>job.LoginFor(b,p,null)).GetAwaiter().GetResult();
                if(state==null)continue;
                pending.Remove(job);
                attempted=true;
                if(state.Phase is JobPhase.Failed or JobPhase.Locked or JobPhase.Skipped)
                {
                    exit=1;
                    Schedules.Alert(b.Name+" · "+p.Name+"\n"+state.Message);
                }
            }
        }while(attempted && pending.Count>0);
        return exit;
    }
}
