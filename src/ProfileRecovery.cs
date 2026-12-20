namespace Starter;

// A recovery copy belongs to this user and this installation. Never take grants
// or an executable approval from a portable backup.
static class ProfileRecovery
{
    sealed record Part(string File,string Default,Func<string,bool> Valid);
    static string Good(string path)=>Path.Combine(Schedules.DirectoryName,"Recovery",Path.GetFileName(path));
    static string Damaged(string path)=>path+"."+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"."+Guid.NewGuid().ToString("N")[..6]+".damaged";

    static IEnumerable<Part> Parts()
    {
        yield return new(Path.Combine(Data,"columns.json"),"[]",text=>
            JsonSerializer.Deserialize<ColumnChoice[]>(text) is {} cols &&
            cols.All(c=>c!=null && !string.IsNullOrEmpty(c.Key) && Enum.IsDefined(c.Mode)) &&
            cols.Select(c=>c.Key).Distinct().Count()==cols.Length);
        yield return new(Path.Combine(Data,"platforms.json"),"[]",text=>
            JsonSerializer.Deserialize<string[]>(text) is {} paths &&
            paths.All(x=>!string.IsNullOrWhiteSpace(x) && !x.Contains('\0')));
        yield return new(Path.Combine(Data,"parameters.json"),"[]",text=>
            JsonSerializer.Deserialize<LaunchKey[]>(text) is {} keys &&
            keys.All(k=>k!=null && !string.IsNullOrWhiteSpace(k.Key) && k.Description!=null && k.Argument!=null));
        yield return new(Path.Combine(Data,"archivers.json"),"{}",text=>
            JsonSerializer.Deserialize<ArchivePaths>(text) is {SevenZip:not null,Rar:not null} a &&
            !a.SevenZip.Contains('\0') && !a.Rar.Contains('\0'));
        yield return new(Path.Combine(Data,"config-checks.json"),"{}",text=>
            JsonSerializer.Deserialize<Dictionary<Guid,ConfigCheck>>(text) is {} entries &&
            entries.All(x=>x.Key!=Guid.Empty && x.Value is {Connection:not null,Error:not null} &&
                (x.Value.Info==null || x.Value.Info is {Name:not null,Version:not null})));
        yield return new(Schedules.Book,"[]",text=>{Schedules.ParseJobs(text);return true;});
        yield return new(ConfigCache.ApprovalFile,"{}",ConfigCache.ValidApprovals);
    }

    internal static void Write(string path,string text)
    {
        Atomic(path,text);
        Remember(path,text);
    }

    static void Remember(string path,string text)
    {
        if(path==ConfigCache.ApprovalFile)return;
        try
        {
            if(path==Schedules.Book)
                text=JsonSerializer.Serialize(Schedules.ParseJobs(text).Select(j=>j with {Binding="",Tool=null,Grant=null}),Json);
            var copy=Good(path);
            if(!File.Exists(copy) || File.ReadAllText(copy)!=text)Atomic(copy,text);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }

    static bool Valid(Part part,string text)
    {
        try {return part.Valid(text);}
        catch(Exception ex) when(ex is JsonException or InvalidDataException or ArgumentException){return false;}
    }

    public static List<string> Check()
    {
        var results=new List<string>();
        foreach(var part in Parts())
        {
            string path=part.File;
            if(!File.Exists(path))continue;
            try
            {
                var text=File.ReadAllText(path);
                if(Valid(part,text)){Remember(path,text);continue;}
                var copy=Good(path);
                var saved=path!=ConfigCache.ApprovalFile && File.Exists(copy)?File.ReadAllText(copy):null;
                bool valid=saved!=null && Valid(part,saved);
                var replacement=valid?saved!:part.Default;
                if(path==Schedules.Book)
                    replacement=JsonSerializer.Serialize(Schedules.ParseJobs(replacement).Select(j=>j with {Binding="",Tool=null,Grant=null}),Json);
                if(Path.GetFileName(path)=="config-checks.json")ConfigCache.RevokeApprovals();
                var broken=Damaged(path);
                File.Copy(path,broken);
                Atomic(path,replacement);
                results.Add(Path.GetFileName(path)+(valid?" — восстановлена сохранённая копия.":" — возвращены исходные настройки.")+
                    (path==ConfigCache.ApprovalFile?" Подтвердите фоновое чтение заново.":"")+
                    (path==Schedules.Book?" Подтвердите расписания заново.":"")+"\nОригинал: "+broken);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                results.Add(Path.GetFileName(path)+" — не удалось восстановить. "+ex.Message);
            }
        }
        try
        {
            foreach(var job in Schedules.Jobs())
            {
                try {Schedules.State(job);}
                catch(Exception e) when(e is InvalidDataException or JsonException)
                {
                    // An unknown last attempt must not be repeated during recovery.
                    var path=Schedules.StatePath(job);
                    var broken=Damaged(path);
                    File.Copy(path,broken);
                    var now=DateTime.Now;
                    Schedules.Record(job,new JobState(job.Rule.Slot(now)??now,JobPhase.Failed,0,
                        Message:"Повреждено состояние задания. Перед ручным повтором проверьте историю."));
                    results.Add("Текущая попытка не будет повторена автоматически. Оригинал: "+broken);
                }
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {results.Add("Проверьте состояние расписаний. "+e.Message);}
        return results;
    }

    internal static bool CanRestoreHistory(Base b)
    {
        var path=Backup.Index(b);
        if(!File.Exists(path) || !File.Exists(Good(path)))return false;
        try {Backup.ParseHistory(File.ReadAllText(path));return false;}
        catch(Exception ex) when(ex is InvalidDataException or JsonException){return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    internal static string RestoreHistory(Base b)
    {
        var path=Backup.Index(b);
        if(!CanRestoreHistory(b))throw new InvalidOperationException("Проверьте файл истории и локальную копию.");
        var saved=File.ReadAllText(Good(path));
        Backup.ParseHistory(saved);
        var bad=Damaged(path);
        File.Copy(path,bad);
        Atomic(path,saved);
        return bad;
    }
}
