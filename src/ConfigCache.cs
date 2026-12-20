namespace Starter;

// Independent from the portable list: a snapshot cannot turn on automated logins.
record ConfigCheck(string Connection,ConfigInfo? Info=null,DateTimeOffset? Confirmed=null,
    DateTimeOffset? Attempt=null,string Error="",bool Auto=false,string? ApprovedClient=null)
{
    public bool Due=>Auto && (Attempt==null || DateTimeOffset.UtcNow-Attempt.Value>=TimeSpan.FromDays(1));
}

sealed class ConfigCache
{
    static string FileName=>Path.Combine(Data,"config-checks.json");
    readonly Dictionary<Guid,ConfigCheck> entries;
    public ConfigCache()
    {
        try
        {
            entries=File.Exists(FileName)?JsonSerializer.Deserialize<Dictionary<Guid,ConfigCheck>>(File.ReadAllText(FileName))??[]:[];
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){entries=[];}
    }
    static string Identity(Base b)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(b.Key.ToUpperInvariant())));
    static string ClientIdentity(Base b)=>Schedules.Hash(JsonSerializer.Serialize(new{
        Exe=b.Platform==""?"":Full(b.Platform),b.Version,b.Bits,b.WindowsAuth
    }));
    public ConfigCheck? Get(Base b)
    {
        if(!entries.TryGetValue(b.Id,out var old) || old?.Connection!=Identity(b))return null;
        return old.Auto && old.ApprovedClient!=ClientIdentity(b)?old with{Auto=false,ApprovedClient=null}:old;
    }

    void Save(Guid id,ConfigCheck? value)
    {
        var next=new Dictionary<Guid,ConfigCheck>(entries);
        if(value==null)next.Remove(id);
        else next[id]=value;
        Atomic(FileName,JsonSerializer.Serialize(next,Json));
        if(value==null)entries.Remove(id);
        else entries[id]=value;
    }
    public void Forget(Base b)=>Save(b.Id,null);
    public void InvalidateAfterRepair(Base b)
    {
        if(Get(b) is {} old)Save(b.Id,new ConfigCheck(old.Connection,Auto:old.Auto,ApprovedClient:old.ApprovedClient));
    }
    public void SetAuto(Base b,bool enabled)=>Save(b.Id,(Get(b)??new(Identity(b))) with
        {Auto=enabled,ApprovedClient=enabled?ClientIdentity(b):null});
    public void Record(Base b,ConfigInfo? info,string error)
    {
        var prior=Get(b)??new(Identity(b));
        var now=DateTimeOffset.Now;
        Save(b.Id,prior with {Info=info??prior.Info, Confirmed=info==null?prior.Confirmed:now, Attempt=now, Error=error});
    }
}

public partial class Main
{
    readonly ConfigCache configs=new();
    readonly CancellationTokenSource stopChecks=new();
    readonly HashSet<Guid> checking=[];
    event Action<Guid>? CheckChanged;
    readonly System.Windows.Threading.DispatcherTimer checkTimer=new(){Interval=TimeSpan.FromMinutes(5)};

    void InitChecks()
    {
        checkTimer.Tick+=(_,_)=>Guard(AutoCheck);
        SessionStarted+=()=>{checkTimer.Start();Guard(AutoCheck);};
        Closed+=(_,_)=>{checkTimer.Stop();stopChecks.Cancel();vault.Dispose();};
    }

    async Task CheckConfiguration(Base b,bool manual,CancellationToken cancel)
    {
        if(scheduledKey!=null && b.Key.Equals(scheduledKey,StringComparison.OrdinalIgnoreCase))
        {
            if(manual)Tell("Дождитесь завершения резервного копирования.");
            return;
        }
        if(!checking.Add(b.Id))return;
        CheckChanged?.Invoke(b.Id);
        try
        {
            if(!manual && b.Cipher!=null && vault.Locked)return;
            var accounts=Credentials(b);
            ConfigInfo? info=null;
            string error="";
            try
            {
                info=await Task.Run(()=>ConfigReader.Read(b,accounts,cancel),cancel);
            }
            catch(Exception ex) when(ex is not OperationCanceledException){error=ex.Message;}
            cancel.ThrowIfCancellationRequested();
            var current=list.Bases.FirstOrDefault(x=>x.Id==b.Id);
            if(current==null || !string.Equals(current.Key,b.Key,StringComparison.OrdinalIgnoreCase) ||
                current.Config!=b.Config || current.Release!=b.Release || current.Platform!=b.Platform ||
                current.Version!=b.Version || current.Cipher!=b.Cipher)return;
            configs.Record(current,info,error);
            if(info!=null)Refresh();
        }
        finally
        {
            checking.Remove(b.Id);
            CheckChanged?.Invoke(b.Id);
        }
    }

    async Task AutoCheck()
    {
        if(checking.Count!=0 || busy || !IsEnabled)return;
        foreach(var id in list.Bases.Where(x=>configs.Get(x)?.Due==true).Select(x=>x.Id).ToArray())
        {
            stopChecks.Token.ThrowIfCancellationRequested();
            var b=list.Bases.Find(x=>x.Id==id);
            if(b==null || busy || !IsEnabled || configs.Get(b)?.Due!=true || b.Cipher!=null && vault.Locked)continue;
            try {await CheckConfiguration(b,false,stopChecks.Token);}
            catch(Exception ex) when(ex is not OperationCanceledException){Status.Text="Проверка конфигурации: "+ex.Message;}
        }
    }
}
