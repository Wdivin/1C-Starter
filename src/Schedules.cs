using System.Globalization;
using System.Security.Principal;

namespace Starter;

sealed class ScheduleRule
{
    public int Days {get;set;}=127; // Windows weekly mask, Sunday = 1
    public int Minute {get;set;}=21*60;
    public int Retries {get;set;}=2;
    public int Delay {get;set;}=15;
    public bool CatchUp {get;set;}=true;
    public DateTime Since {get;set;}
    public string Time=>TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(Minute)).ToString("HH:mm",CultureInfo.InvariantCulture);
    public string Summary=>(Days switch{127=>"Ежедневно",62=>"Пн–Пт",_=>string.Join(", ",DayNames.Where(x=>(x.Mask&Days)!=0).Select(x=>x.Name))})+" · "+Time;
    public static readonly (int Mask,string Name)[] DayNames=[(2,"Пн"),(4,"Вт"),(8,"Ср"),(16,"Чт"),(32,"Пт"),(64,"Сб"),(1,"Вс")];
    public void Validate()
    {
        if(Days is <1 or >127 || Minute is <0 or >=1440 || Retries is <0 or >10 || Delay is <1 or >120)
            throw new InvalidDataException("Укажите дни, время, от 0 до 10 повторов и интервал от 1 до 120 минут.");
    }
    public DateTime? Slot(DateTime now,bool next=false)
    {
        Validate();
        for(int i=0;i<=7;i++)
        {
            var candidate=now.Date.AddDays(next?i:-i).AddMinutes(Minute);
            if((Days & 1<<(int)candidate.DayOfWeek)==0 || candidate<Since)continue;
            if(next?candidate>now:candidate<=now)return candidate;
        }
        return null;
    }
}

enum JobPhase { Running, Done, Retry, Locked, Failed, Skipped }
record JobState(DateTime Slot,JobPhase Phase,int Attempts,DateTime RetryAt=default,string Message="");
record ScheduledJob(Guid BaseId,Guid PlanId,string Binding,ScheduleRule Rule,byte[]? Grant=null,ToolApproval? Tool=null)
{
    internal string Key=>BaseId.ToString("N")+"-"+PlanId.ToString("N");
    internal static string Fingerprint(Base b,BackupPlan p)=>Schedules.Hash(JsonSerializer.Serialize(new{
        b.Key,b.Id,b.Platform,b.Version,b.Bits,Plan=p.Id,p.Template,p.Format,p.Folders,p.Keep,p.Prefix
    }));
    static string ApprovalKey(Base b,BackupPlan p,ToolApproval? tool)=>
        p.Format=="ZIP"?Fingerprint(b,p):Schedules.Hash(JsonSerializer.Serialize(new{
            Settings=Fingerprint(b,p),Tool=tool,Windows=!BackupPlan.IsArchive(p.Format) && b.WindowsAuth,
            Profile=BackupPlan.IsArchive(p.Format)?null:b.Cipher
        }));
    public bool Matches(Base b,BackupPlan p)=>!b.IsWeb && BaseId==b.Id && PlanId==p.Id && (p.Format=="ZIP" || Tool!=null)
        && Binding==ApprovalKey(b,p,Tool);
    public static ScheduledJob Create(Base b,BackupPlan plan,ScheduleRule rule)
    {
        b.RequireDirect();
        return Approved(b,plan,rule,plan.Format=="ZIP"?null:ToolApproval.Capture(b,plan.Format));
    }
    static ScheduledJob Approved(Base b,BackupPlan p,ScheduleRule rule,ToolApproval? tool)=>
        new(b.Id,p.Id,ApprovalKey(b,p,tool),rule,Tool:tool);
    byte[] Entropy(Base b)=>SHA256.HashData(Encoding.UTF8.GetBytes(Schedules.Instance+Binding+b.Cipher));
    public ScheduledJob Permit(Base b,Login login)
    {
        byte[] plain=JsonSerializer.SerializeToUtf8Bytes(login);
        try {return this with {Grant=ProtectedData.Protect(plain,Entropy(b),DataProtectionScope.CurrentUser)};}
        finally {CryptographicOperations.ZeroMemory(plain);}
    }
    public Accounts? LoginFor(Base b,BackupPlan p,Vault? vault)
    {
        if(!Matches(b,p))return null;
        if(BackupPlan.IsArchive(p.Format) || b.WindowsAuth || b.Cipher==null)return new();
        if(vault is {Locked:false})return new(){Designer=vault.Open(b).Designer};
        if(Grant==null)return null;
        try
        {
            var plain=ProtectedData.Unprotect(Grant,Entropy(b),DataProtectionScope.CurrentUser);
            try{return new(){Designer=JsonSerializer.Deserialize<Login>(plain)!};}
            finally {CryptographicOperations.ZeroMemory(plain);}
        }
        catch(CryptographicException){return null;}
    }
}

static class Schedules
{
    internal static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static readonly string User=GetSid();
    static string GetSid()
    {
        using var identity=WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    }
    internal static string Instance=>InstanceFor(Root);
    internal static string InstanceFor(string folder)=>Hash(Environment.MachineName+"|"+User+"|"+Path.TrimEndingDirectorySeparator(folder).ToUpperInvariant())[..24];
    internal static string? TestDirectory;
    internal static string DirectoryName=>TestDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "1C-Starter","Schedules",Instance);
    internal static string Book=>Path.Combine(DirectoryName,"jobs.json");
    internal static string EnabledFile=>Path.Combine(DirectoryName,"windows.enabled");
    internal static string Notice=>Path.Combine(DirectoryName,"notice.txt");
    internal static void Alert(string message)
    {
        var previous=File.Exists(Notice)?File.ReadAllText(Notice)+"\n\n":"";
        var text=previous+$"{DateTime.Now:dd.MM HH:mm} · {message}";
        Atomic(Notice,text.Length>12000?"…\n"+text[^12000..]:text);
    }
    internal static List<ScheduledJob> ParseJobs(string text)
    {
        var jobs=JsonSerializer.Deserialize<List<ScheduledJob>>(text);
        if(jobs==null || jobs.Any(j=>j==null || j.Rule==null || j.Binding==null ||
            j.Tool!=null && (string.IsNullOrWhiteSpace(j.Tool.Exe) || j.Tool.Digest?.Length!=64) || j.BaseId==Guid.Empty ||
            j.PlanId==Guid.Empty) || jobs.Select(j=>j.Key).Distinct().Count()!=jobs.Count)
            throw new InvalidDataException("Повреждён список расписаний.");
        foreach(var job in jobs)job.Rule.Validate();
        return jobs;
    }
    internal static List<ScheduledJob> Jobs()=>File.Exists(Book)?ParseJobs(File.ReadAllText(Book)):[];
    internal static ScheduledJob? Find(Base b,BackupPlan plan)=>Jobs().FirstOrDefault(x=>x.BaseId==b.Id && x.PlanId==plan.Id);
    internal static string StatePath(ScheduledJob job)=>Path.Combine(DirectoryName,job.Key+".json");
    internal static JobState ParseState(string text)
    {
        var state=JsonSerializer.Deserialize<JobState>(text);
        if(state==null || state.Slot==default || !Enum.IsDefined(state.Phase) || state.Message==null ||
            state.Attempts<0 || state.Phase==JobPhase.Retry && state.RetryAt<state.Slot)
            throw new InvalidDataException("Повреждено состояние задания.");
        return state;
    }
    internal static JobState? State(ScheduledJob job)=>File.Exists(StatePath(job))?ParseState(File.ReadAllText(StatePath(job))):null;
    internal static void Record(ScheduledJob job,JobState state)=>
        Atomic(StatePath(job),JsonSerializer.Serialize(state,Json));

    internal static void Write(List<ScheduledJob> jobs)
    {
        ProfileRecovery.Write(Book,JsonSerializer.Serialize(jobs,Json));
        if(File.Exists(EnabledFile))WindowsSchedule.Configure(jobs,jobs.Count>0);
    }

    static void Suspend(ScheduledJob job)
    {
        var jobs=Jobs();
        int index=jobs.FindIndex(x=>x.Key==job.Key && x.Binding==job.Binding);
        if(index<0)return;
        jobs[index]=job with{Binding="",Tool=null,Grant=null};
        ProfileRecovery.Write(Book,JsonSerializer.Serialize(jobs,Json));
    }

    internal static void Apply(Base b,bool confirmTool=false,Dictionary<Guid,ScheduledJob>? prepared=null)
    {
        var jobs=Jobs();
        bool changed=jobs.RemoveAll(j=>j.BaseId==b.Id && b.BackupPlans.All(p=>p.Id!=j.PlanId))>0;
        foreach(var plan in b.BackupPlans)
        {
            if(!plan.ScheduleEdited)continue;
            changed=true;
            var old=jobs.Find(j=>j.BaseId==b.Id && j.PlanId==plan.Id);
            if(old!=null)jobs.Remove(old);
            if(plan.Schedule!=null)
            {
                plan.Schedule.Validate();
                var job=prepared?[plan.Id]??ScheduledJob.Create(b,plan,plan.Schedule);
                if(old?.Binding==job.Binding)job=job with{Grant=old.Grant};
                else if(confirmTool && job.Tool!=null && !job.Tool.Confirm("Разрешить запуск по расписанию для «"+b.Name+"»?"))
                    throw new OperationCanceledException("Новое расписание не применено.");
                jobs.Add(job);
            }
            plan.ScheduleEdited=false;
        }
        if(changed)Write(jobs);
    }

    internal static bool IsBusy(Exception e)
    {
        for(Exception? current=e;current!=null;current=current.InnerException)
            if(current is DatabaseBusyException || current is IOException && (current.HResult&0xffff) is 32 or 33)return true;
        return false;
    }

    internal static void Log(Base b,BackupPlan plan,string reason)
    {
        Backup.LogSchedule(b,plan,reason);
    }

    internal static async Task<JobState?> Run(ScheduledJob job,Base b,BackupPlan plan,DateTime now,
        Func<Accounts?> login, bool retryLocked=false)
    {
        if(!job.Matches(b,plan))return null;
        var rule=job.Rule;
        if(rule.Slot(now) is not DateTime slot)return null;
        Directory.CreateDirectory(DirectoryName);
        FileStream lease;
        try {lease=File.Open(Path.Combine(DirectoryName,"run-"+Hash(b.Key.ToUpperInvariant())+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException ex) when(IsBusy(ex)){return null;}
        using var held=lease;
        var last=State(job);
        if(last!=null && last.Slot>slot)return null;
        bool same=last?.Slot==slot;
        int attempts=same?last!.Attempts:0;
        JobState Finish(JobPhase phase,string note="",DateTime retry=default,bool log=true)
        {
            var state=new JobState(slot,phase,attempts,retry,note);
            Record(job,state);
            ScheduleHistory.Record(job,state);
            if(log)Log(b,plan,note);
            return state;
        }
        if(same && last!.Phase==JobPhase.Running)
            return Finish(JobPhase.Failed,"Предыдущая попытка была прервана. Проверьте историю копий перед ручным повтором.");
        if(same && !(last!.Phase==JobPhase.Retry && last.RetryAt<=now || last.Phase==JobPhase.Locked && retryLocked))return null;
        // A retry has its own due time, possibly on the next day. Explicit unlocks
        // are user commands, not late timer ticks.
        DateTime? due=!same?slot:last!.Phase==JobPhase.Retry?last.RetryAt:null;
        if(!rule.CatchUp && due.HasValue && now-due.Value>=TimeSpan.FromMinutes(2))
            return Finish(JobPhase.Skipped,"Пропущено по настройке расписания.");
        FileStream? verified=null;
        if(plan.Format!="ZIP")
        {
            try {verified=job.Tool!.Open(b,plan.Format);}
            catch(Exception ex) when(ex is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if(ex is ToolChangedException)Suspend(job);
                return Finish(JobPhase.Failed,"Фоновый запуск остановлен. "+ex.Message+" Проверьте программу и сохраните расписание заново.");
            }
        }
        using var pinned=verified;
        Accounts? credentials;
        try {credentials=login();}
        catch(Exception ex){return Finish(JobPhase.Failed,ex.Message);}
        if(credentials==null)
            return Finish(JobPhase.Locked,"Хранилище закрыто. Разблокируйте его в разделе «Расписание копий» для повтора.");
        attempts++;
        // Persist the claim first so a second process or a restart cannot repeat this slot.
        Record(job,new(slot,JobPhase.Running,attempts));
        try
        {
            if(!b.Remote)
            {
                using var check=IntegrityTarget.Exclusive(Path.Combine(Full(b.Folder),"1Cv8.1CD"));
            }
            var run=Clone(b);
            if(!BackupPlan.IsArchive(plan.Format))run.Platform=pinned!.Name;
            await Backup.Save(run,credentials,plan,purpose:Backup.Scheduled,archiveExe:pinned?.Name);
            return Finish(JobPhase.Done,log:false);
        }
        catch(Exception ex)
        {
            bool logged=ex is BackupAttemptException;
            if(ex is not BackupAttemptException {RetryIfBusy:false} && IsBusy(ex) && attempts<=rule.Retries)
            {
                var retry=now.Date.AddHours(now.Hour).AddMinutes(now.Minute+rule.Delay);
                return Finish(JobPhase.Retry,$"База занята. Повтор {attempts} из {rule.Retries} в {retry:dd.MM HH:mm}.",retry,!logged);
            }
            return Finish(JobPhase.Failed,ex.Message,log:!logged);
        }
    }
}

sealed class DatabaseBusyException(string message):IOException(message);
sealed class BackupAttemptException(string message,Exception? inner,bool retryIfBusy=true):IOException(message,inner)
{
    internal bool RetryIfBusy=>retryIfBusy;
}
