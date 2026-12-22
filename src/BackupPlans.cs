namespace Starter;

public sealed class BackupPlan
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string Name {get;set;}="Основной";
    public string Format {get;set;}="DT";
    public string Template {get;set;}="{Prefix}_{IBName}_{Date}_{Time}";
    public string Prefix {get;set;}="";
    public List<string> Folders {get;set;}=["Backups"];
    public int Keep {get;set;}
    // A dialog draft only. Schedules and permissions are local to this installation.
    internal ScheduleRule? Schedule {get;set;}
    internal bool ScheduleEdited {get;set;}

    internal static bool IsArchive(string format)=>format is "ZIP" or "7z" or "RAR";
    internal static BackupPlan Default(Base b)=>new(){Format=b.Remote && IsArchive(b.Format)?"DT":b.Format,
        Prefix=b.Prefix,Folders=[b.BackupDir]};
    internal static BackupPlan Active(Base b)=>b.BackupPlans.FirstOrDefault(x=>x.Id==b.SelectedPlan)
        ?? b.BackupPlans.FirstOrDefault() ?? Default(b);
    internal void Validate(Base b)
    {
        if(b.IsWeb)throw new InvalidDataException(WebPublication.Unsupported);
        if(Id==Guid.Empty || string.IsNullOrWhiteSpace(Name) || string.IsNullOrWhiteSpace(Template))
            throw new InvalidDataException("Заполните название сценария и шаблон.");
        if(Format is not ("DT" or "CF") && !IsArchive(Format))
            throw new InvalidDataException("Неизвестный формат резервной копии.");
        if(IsArchive(Format) && b.Remote)
            throw new InvalidDataException("Выберите DT или CF для серверной базы.");
        if(Keep is <0 or >9999)throw new InvalidDataException("Лимит копий должен быть от 0 до 9999.");
        if(Folders.Count is <1 or >3 || Folders.Any(string.IsNullOrWhiteSpace) ||
            Folders.Select(x=>Path.TrimEndingDirectorySeparator(Full(x))).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Folders.Count)
            throw new InvalidDataException("Укажите от одного до трёх разных каталогов.");
        _=FileName(b,DateTime.Now);
    }

    internal string FileName(Base b,DateTime time)
    {
        string s=Regex.Replace(Template,@"\{([^{}]*)\}",m=>m.Groups[1].Value.ToLowerInvariant() switch {
            "prefix"=>Prefix,"ibname"=>b.Name,"date"=>time.ToString("yyyyMMdd"),"time"=>time.ToString("HHmmss"),
            "date4"=>time.ToString("yyyyMMdd_HHmmss"),"script"=>Name,"version"=>b.Version,
            _=>throw new InvalidDataException("Неизвестная подстановка "+m.Value)
        });
        foreach(char c in Path.GetInvalidFileNameChars())s=s.Replace(c,'_');
        s=s.Trim(' ','.','_');
        if(s.Length is 0 or >200)throw new InvalidDataException("После подстановки имя файла должно содержать от 1 до 200 символов.");
        return s+"."+Format.ToLowerInvariant();
    }
}

record BackupStep(string Title,int? Percent=null,ExportWait? Export=null);
record BackupFile(string Path,long Length,string Hash);
record HistoryEntry(DateTimeOffset Created,Guid PlanId,string Scenario,string Platform,string Format,
    string Purpose,List<BackupFile> Files,string Error="")
{
    public Guid AttemptId {get;init;}
    public string Date=>Created.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss");
    public string Size=>Files.Count==0?"—":Cache.Format(Files[0].Length);
    public string Status=>Error.StartsWith("Операция прервана")?"Прервано":Error.StartsWith("Выгрузка отменена")?"Отменено":Error.StartsWith("Пропущено")?"Пропуск":Error.StartsWith("Хранилище закрыто")?"Ожидает":
        Error.StartsWith("База занята. Повтор")?"Повтор":Error!=""?(Files.Count==0?"Ошибка":"Частично"):$"Готово · {Files.Count}";
    public string Label=>Purpose=="План"?Scenario:Purpose==Backup.Scheduled?"По времени · "+Scenario:Purpose;
    public string Details=>string.Join("\n",Files.Select(x=>x.Path))+(Error==""?"":"\n"+Error);
}

static partial class Backup
{
    internal const string Scheduled="Расписание";
    internal static void LogSchedule(Base b,BackupPlan plan,string message)
    {
        var history=History(b);
        history.Insert(0,new(DateTimeOffset.Now,plan.Id,plan.Name,b.Version,plan.Format,Scheduled,[],message));
        ProfileRecovery.Write(Index(b),JsonSerializer.Serialize(history,Json));
    }
    internal static string Index(Base b)=>Path.Combine(Data,"BackupHistory",b.Id.ToString("D")+".json");
    static string Pending(Base b)=>Index(b)+".pending";

    // Recovery is informational. A file left after a crash has no verified hash yet.
    sealed record InFlight(Guid Id,DateTimeOffset Started,Guid PlanId,string Scenario,string Platform,
        string Format,string Purpose,string[] Destinations);

    internal static List<HistoryEntry> ParseHistory(string text)
    {
        var rows=JsonSerializer.Deserialize<List<HistoryEntry>>(text,Json);
        if(rows==null || rows.Any(row=>row==null || row.Files==null || row.Error==null ||
            row.Files.Any(f=>f==null || string.IsNullOrWhiteSpace(f.Path) || f.Length<=0 ||
                f.Hash==null || !Regex.IsMatch(f.Hash,@"^[0-9a-fA-F]{64}$"))))
            throw new InvalidDataException("Некорректные записи в истории.");
        return rows;
    }
    public static List<HistoryEntry> History(Base b)
    {
        try
        {
            List<HistoryEntry> rows;
            try {rows=ParseHistory(File.ReadAllText(Index(b)));}
            catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException){rows=[];}
            if(File.Exists(Pending(b)))
            {
                var job=JsonSerializer.Deserialize<InFlight>(File.ReadAllText(Pending(b)),Json);
                if(job==null || job.Id==Guid.Empty || job.Destinations==null)
                    throw new InvalidDataException("Повреждена запись незавершённой операции.");
                if(!rows.Any(row=>row.AttemptId==job.Id))
                    rows.Insert(0,new HistoryEntry(job.Started,job.PlanId,job.Scenario,job.Platform,job.Format,job.Purpose,[],
                        "Операция прервана до записи результата. Проверьте файлы перед использованием. "+
                        "Не восстанавливайте из .partial. Ожидаемые пути:\n"+string.Join("\n",job.Destinations)){AttemptId=job.Id});
            }
            return rows;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            throw new BackupAttemptException("Не удалось прочитать историю копий. Проверьте файл:\n"+Index(b)+"\n"+ex.Message,
                ex,retryIfBusy:false);
        }
    }
    static string SavePath(string path)
    {
        string relative=Path.GetRelativePath(Root,path);
        return relative.StartsWith(@"..\",StringComparison.Ordinal)?path:relative;
    }
    static string Hash(string path)
    {
        using var stream=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    public static string Verified(BackupFile file)
    {
        using var verified=OpenVerified(file);
        return verified.Name;
    }
    static FileStream OpenVerified(BackupFile file)
    {
        string path=Full(file.Path);
        var input=File.OpenRead(path);
        try
        {
            if(input.Length!=file.Length || Convert.ToHexString(SHA256.HashData(input))!=file.Hash)
                throw new IOException("Файл изменён после создания:\n"+path);
            return input;
        }
        catch {input.Dispose();throw;}
    }
    internal static void CopyFile(BackupFile source,Stream input,string path,IProgress<BackupStep>? progress)
    {
        var temp=path+"."+Guid.NewGuid().ToString("N")+".partial";
        bool moved=false;
        try
        {
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                Transfer(input,output,source.Length,"Копирование в "+Path.GetDirectoryName(path),progress);
                output.Flush(true);
            }
            if(Hash(temp)!=source.Hash)throw new IOException("Копия не прошла проверку SHA-256.");
            File.Move(temp,path);
            moved=true;
        }
        finally {if(!moved && File.Exists(temp))File.Delete(temp);}
    }

    static void FinishAttempt(Base b,List<HistoryEntry> history,HistoryEntry result)
    {
        history.Insert(0,result);
        WriteHistory(b,history);
        // If deletion fails, the matching ID in the durable history still wins.
        try {File.Delete(Pending(b));}
        catch(Exception ex) when(ex is UnauthorizedAccessException or IOException) { }
    }

    static string WriteError(Exception error)=>(error.HResult&0xffff) is 39 or 112
        ? "Недостаточно свободного места для записи.":error.Message;

    static string Locations(IEnumerable<BackupFile> files)=>string.Join("\n",files.Select(f=>Full(f.Path)));

    static void WriteHistory(Base b,List<HistoryEntry> history,bool afterPruning=false)
    {
        try {ProfileRecovery.Write(Index(b),JsonSerializer.Serialize(history,Json));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            var entry=history[0];
            string paths=entry.Files.Count==0?"":"\nФайлы этой попытки:\n"+Locations(entry.Files);
            string note=entry.Error==""?"":"\n"+entry.Error;
            string retention=afterPruning?"Проверьте историю после очистки.":"Старые копии не удалялись.";
            throw new BackupAttemptException($"Не удалось сохранить историю копий. {WriteError(ex)}{paths}{note}\n{retention}",
                ex,retryIfBusy:false);
        }
    }

    static void Prune(List<HistoryEntry> history,BackupPlan plan,List<string> warnings)
    {
        if(plan.Keep==0)return;
        foreach(string dir in plan.Folders.Select(x=>Path.TrimEndingDirectorySeparator(Full(x))))
        {
            // The caller has verified and holds one new file open in each destination.
            int safe=1;
            foreach(var entry in history.Skip(1).Where(x=>x.PlanId==plan.Id && x.Format==plan.Format && x.Purpose is "План" or Scheduled && x.Error==""))
            {
                foreach(var file in entry.Files.ToArray())
                {
                    string path=Full(file.Path);
                    if(!dir.Equals(Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase) ||
                        !Path.GetExtension(path).Equals("."+plan.Format,StringComparison.OrdinalIgnoreCase)) continue;
                    if(!File.Exists(path))continue;
                    try
                    {
                        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))continue;
                        Verified(file);
                        if(++safe<=plan.Keep)continue;
                        File.Delete(path);
                        entry.Files.Remove(file);
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                    {warnings.Add($"Сохранён старый файл {path}: {ex.Message}");}
                }
            }
        }
        history.RemoveAll(x=>x.Files.Count==0 && x.Error=="");
    }

    // Called from a background task. Commit the history before rotating old copies.
    public static async Task<HistoryEntry> Save(Base b,Accounts accounts,BackupPlan plan,
        IProgress<BackupStep>? progress=null,string purpose="План",string? archiveExe=null)
    {
        plan.Validate(b);
        var history=History(b);
        var now=DateTimeOffset.Now;
        var files=new List<BackupFile>();
        var errors=new List<string>();
        Exception? exportFailure=null;
        bool started=false,published=false;
        var platform=b.Version;
        string name=plan.FileName(b,now.LocalDateTime);
        string[] destinations=plan.Folders.Select(Full).ToArray();
        // An absent file can still have a history entry. Reusing it would let an old
        // entry prune today's backup when both hashes match.
        var reserved=history.SelectMany(x=>x.Files).Select(x=>Full(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string candidate=name;
        for(int i=1;destinations.Any(x=>reserved.Contains(Path.Combine(x,candidate)) || File.Exists(Path.Combine(x,candidate)));i++)
            candidate=Path.GetFileNameWithoutExtension(name)+"_"+i+Path.GetExtension(name);
        if(File.Exists(Pending(b)) && history.Count>0)WriteHistory(b,history);
        var attempt=new InFlight(Guid.NewGuid(),now,plan.Id,plan.Name,platform,plan.Format,purpose,
            destinations.Select(dir=>Path.Combine(dir,candidate)).ToArray());
        try { Atomic(Pending(b),JsonSerializer.Serialize(attempt,Json)); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            throw new BackupAttemptException("Не удалось записать начало копирования. "+WriteError(ex),ex,retryIfBusy:false);
        }
        foreach(var dir in destinations)
        {
            string path=Path.Combine(dir,candidate);
            try
            {
                Directory.CreateDirectory(dir);
                if(files.Count==0)
                {
                    if(!BackupPlan.IsArchive(plan.Format))
                        platform=FileVersionInfo.GetVersionInfo(Launch.Resolve(b,true)).FileVersion??b.Version;
                    progress?.Report(new("Создание "+plan.Format+" · "+b.Name));
                    started=true;
                    await Run(b,accounts,path,false,progress,archiveExe);
                    published=true;
                    progress?.Report(new("Проверка файла "+candidate));
                    files.Add(new(SavePath(path),new FileInfo(path).Length,Hash(path)));
                }
                else
                {
                    using var input=File.OpenRead(Full(files[0].Path));
                    CopyFile(files[0],input,path,progress);
                    files.Add(files[0] with {Path=SavePath(path)});
                }
            }
            catch(ExportCancelledException ex)
            {
                FinishAttempt(b,history,new HistoryEntry(now,plan.Id,plan.Name,platform,plan.Format,purpose,[],ex.Message){AttemptId=attempt.Id});
                throw;
            }
            catch(Exception ex)
            {
                errors.Add(path+" — "+WriteError(ex));
                // Availability of a share can change during the export. Only fall back
                // to another target before the first export has actually begun.
                if(files.Count==0 && started){exportFailure=ex;break;}
            }
        }
        var entry=new HistoryEntry(now,plan.Id,plan.Name,platform,plan.Format,purpose,files,string.Join("\n",errors)){AttemptId=attempt.Id};
        FinishAttempt(b,history,entry);
        if(errors.Count>0)
            throw new BackupAttemptException((files.Count!=0?"Создано частично. Файлы сохранены:\n"+Locations(files):
                published?"Файл записан, но его не удалось проверить.":"Копия не создана.")+
                "\n"+entry.Error+"\nСтарые копии не удалялись.",exportFailure,retryIfBusy:!published);
        if(purpose is "План" or Scheduled && plan.Keep>0)
        {
            progress?.Report(new("Проверка лимита хранения"));
            var warnings=new List<string>();
            var held=new List<FileStream>();
            try
            {
                foreach(var file in files)
                {
                    try {held.Add(OpenVerified(file));}
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                    {
                        var error="Не удалось подтвердить новую копию перед очисткой. Старые копии сохранены.\n"+
                            Full(file.Path)+" — "+WriteError(ex);
                        history[0]=entry with {Error=error};
                        WriteHistory(b,history);
                        throw new BackupAttemptException(error,ex,retryIfBusy:false);
                    }
                }
                Prune(history,plan,warnings);
                WriteHistory(b,history,afterPruning:true);
            }
            finally {foreach(var stream in held)stream.Dispose();}
            if(warnings.Count>0)throw new IOException("Новая копия создана: "+files[0].Path+"\n"+string.Join("\n",warnings));
        }
        return entry;
    }

    public static BackupPlan Special(Base b,string prefix)=>new()
    {
        Name=prefix,Prefix=prefix,Format="DT",Folders=[ActiveFolder(b)]
    };
    public static string ActiveFolder(Base b)=>BackupPlan.Active(b).Folders.FirstOrDefault()??b.BackupDir;
}
