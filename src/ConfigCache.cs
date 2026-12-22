namespace Starter;

// Independent from the portable list: a snapshot cannot turn on automated logins.
record ConfigCheck(string Connection,ConfigInfo? Info=null,DateTimeOffset? Confirmed=null,
    DateTimeOffset? Attempt=null,string Error="",bool Auto=false,string? ApprovedClient=null)
{
    public bool Due=>Auto && (Attempt==null || DateTimeOffset.UtcNow-Attempt.Value>=TimeSpan.FromDays(1));
}

sealed class ConfigCache
{
    sealed record Approval(string Binding,ToolApproval Tool);
    internal static string ApprovalFile=>Path.Combine(Schedules.DirectoryName,"config-approvals.json");
    internal static bool ValidApprovals(string text)=>
        JsonSerializer.Deserialize<Dictionary<Guid,Approval>>(text) is {} records &&
        records.All(pair=>pair.Key!=Guid.Empty && pair.Value?.Binding?.Length==64 &&
            !string.IsNullOrWhiteSpace(pair.Value.Tool?.Exe) && pair.Value.Tool.Digest?.Length==64);
    Dictionary<Guid,Approval> approvals=[];
    internal static void RevokeApprovals()
    {
        if(File.Exists(ApprovalFile))Atomic(ApprovalFile,"{}");
    }
    internal void ReloadApprovals()
    {
        try
        {
            approvals=File.Exists(ApprovalFile)?
                JsonSerializer.Deserialize<Dictionary<Guid,Approval>>(File.ReadAllText(ApprovalFile))??[]:[];
        }
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){approvals=[];}
    }
    static string FileName=>Path.Combine(Data,"config-checks.json");
    readonly Dictionary<Guid,ConfigCheck> entries;
    public ConfigCache()
    {
        ReloadApprovals();
        try
        {
            entries=File.Exists(FileName)?JsonSerializer.Deserialize<Dictionary<Guid,ConfigCheck>>(File.ReadAllText(FileName))??[]:[];
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){entries=[];}
    }
    static string Identity(Base b)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(b.Key.ToUpperInvariant())));
    static string ClientIdentity(Base b)=>Schedules.Hash(JsonSerializer.Serialize(new{
        b.Id,b.Key,Exe=b.Platform==""?"":Full(b.Platform),b.Version,b.Bits,b.WindowsAuth,b.Cipher
    }));
    public ConfigCheck? Get(Base b)
    {
        if(!entries.TryGetValue(b.Id,out var old) || old?.Connection!=Identity(b))return null;
        if(old.Auto && (old.ApprovedClient!=ClientIdentity(b) || !approvals.TryGetValue(b.Id,out var local) ||
            local?.Tool==null || local.Binding!=old.ApprovedClient))
            return old with{Auto=false,ApprovedClient=null,Error="Подтвердите фоновую проверку заново."};
        return old;
    }

    void Save(Guid id,ConfigCheck? value)
    {
        var next=new Dictionary<Guid,ConfigCheck>(entries);
        if(value==null)next.Remove(id);
        else next[id]=value;
        ProfileRecovery.Write(FileName,JsonSerializer.Serialize(next,Json));
        if(value==null)entries.Remove(id);
        else entries[id]=value;
    }
    void Permit(Guid id,Approval? approval)
    {
        var next=new Dictionary<Guid,Approval>(approvals);
        if(approval==null){if(!next.Remove(id))return;}
        else next[id]=approval;
        Atomic(ApprovalFile,JsonSerializer.Serialize(next,Json));
        approvals=next;
    }
    public void Forget(Base b){Permit(b.Id,null);Save(b.Id,null);}
    public void InvalidateAfterRepair(Base b)
    {
        if(Get(b) is {} old)Save(b.Id,new ConfigCheck(old.Connection,Auto:old.Auto,ApprovedClient:old.ApprovedClient));
    }
    public void SetAuto(Base b,bool enabled,ToolApproval? approved=null)
    {
        if(enabled)b.RequireDirect();
        var current=Get(b)??new(Identity(b));
        string? binding=enabled?ClientIdentity(b):null;
        Permit(b.Id,enabled?new Approval(binding!,approved??ToolApproval.Capture(b)):null);
        Save(b.Id,current with{Auto=enabled,ApprovedClient=binding,Error=enabled?"":current.Error});
    }
    public ToolApproval? AuthorizedTool(Base b)=>Get(b)?.Auto==true?approvals[b.Id].Tool:null;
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
        if(b.IsWeb)return;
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
            var approved=manual?null:configs.AuthorizedTool(b);
            if(!manual && approved==null)return;
            var accounts=Credentials(b);
            ConfigInfo? info=null;
            string error="";
            bool invalidTool=false;
            try
            {
                info=await Task.Run(async()=>{
                    if(manual)return await ConfigReader.Read(b,accounts,cancel);
                    FileStream locked;
                    try {locked=approved!.Open(b);}
                    catch {invalidTool=true;throw;}
                    using(locked)
                    {
                        var exact=Clone(b);
                        exact.Platform=locked.Name;
                        return await ConfigReader.Read(exact,accounts,cancel);
                    }
                },cancel);
            }
            catch(Exception ex) when(ex is not OperationCanceledException){error=ex.Message;}
            cancel.ThrowIfCancellationRequested();
            var current=list.Bases.FirstOrDefault(x=>x.Id==b.Id);
            if(current==null || !string.Equals(current.Key,b.Key,StringComparison.OrdinalIgnoreCase) ||
                current.Config!=b.Config || current.Release!=b.Release || current.Platform!=b.Platform ||
                current.Version!=b.Version || current.Bits!=b.Bits || current.WindowsAuth!=b.WindowsAuth || current.Cipher!=b.Cipher)return;
            if(invalidTool)
            {
                configs.SetAuto(current,false);
                error="Фоновая проверка отключена. "+error;
                Status.Text=current.Name+" · "+error;
            }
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
        if(checking.Count!=0 || preparing || busy || !IsEnabled)return;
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
