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
    public string Date=>Created.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss");
    public string Size=>Files.Count==0?"—":Cache.Format(Files[0].Length);
    public string Status=>Error.StartsWith("Выгрузка отменена")?"Отменено":Error.StartsWith("Пропущено")?"Пропуск":Error.StartsWith("Хранилище закрыто")?"Ожидает":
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
        Atomic(Index(b),JsonSerializer.Serialize(history,Json));
    }
    static string Index(Base b)=>Path.Combine(Data,"BackupHistory",b.Id.ToString("D")+".json");
    public static List<HistoryEntry> History(Base b)=>File.Exists(Index(b))
        ? JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(Index(b)),Json)??throw new InvalidDataException("Повреждена история копий.")
        : [];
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
        string path=Full(file.Path);
        if(!File.Exists(path) || new FileInfo(path).Length!=file.Length || Hash(path)!=file.Hash)
            throw new IOException("Файл отсутствует или изменён после создания:\n"+path);
        return path;
    }
    static void CopyFile(BackupFile source,string path,IProgress<BackupStep>? progress)
    {
        var temp=path+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            using(var input=File.OpenRead(Full(source.Path)))
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                Transfer(input,output,source.Length,"Копирование в "+Path.GetDirectoryName(path),progress);
            if(Hash(temp)!=source.Hash)throw new IOException("Копия не прошла проверку SHA-256.");
            File.Move(temp,path);
        }
        finally {File.Delete(temp);}
    }

    static void Prune(List<HistoryEntry> history,BackupPlan plan,List<string> warnings)
    {
        if(plan.Keep==0)return;
        foreach(string dir in plan.Folders.Select(x=>Path.TrimEndingDirectorySeparator(Full(x))))
        {
            int safe=0;
            foreach(var entry in history.Where(x=>x.PlanId==plan.Id && x.Format==plan.Format && x.Purpose is "План" or Scheduled && x.Error==""))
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
        IProgress<BackupStep>? progress=null,string purpose="План")
    {
        plan.Validate(b);
        var history=History(b);
        var now=DateTimeOffset.Now;
        var files=new List<BackupFile>();
        var errors=new List<string>();
        Exception? exportFailure=null;
        var platform=b.Version;
        string name=plan.FileName(b,now.LocalDateTime);
        string[] destinations=plan.Folders.Select(Full).ToArray();
        // An absent file can still have a history entry. Reusing it would let an old
        // entry prune today's backup when both hashes match.
        var reserved=history.SelectMany(x=>x.Files).Select(x=>Full(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string candidate=name;
        for(int i=1;destinations.Any(x=>reserved.Contains(Path.Combine(x,candidate)) || File.Exists(Path.Combine(x,candidate)));i++)
            candidate=Path.GetFileNameWithoutExtension(name)+"_"+i+Path.GetExtension(name);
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
                    await Run(b,accounts,path,false,progress);
                    progress?.Report(new("Проверка файла "+candidate));
                    files.Add(new(SavePath(path),new FileInfo(path).Length,Hash(path)));
                }
                else
                {
                    CopyFile(files[0],path,progress);
                    files.Add(files[0] with {Path=SavePath(path)});
                }
            }
            catch(ExportCancelledException ex)
            {
                history.Insert(0,new HistoryEntry(now,plan.Id,plan.Name,platform,plan.Format,purpose,[],ex.Message));
                Atomic(Index(b),JsonSerializer.Serialize(history,Json));
                throw;
            }
            catch(Exception ex)
            {
                errors.Add(dir+" — "+ex.Message);
                if(files.Count==0 && Directory.Exists(dir))exportFailure=ex;
                // A failed export must not be retried against the live database for each mirror.
                if(files.Count==0 && Directory.Exists(dir))break;
            }
        }
        var entry=new HistoryEntry(now,plan.Id,plan.Name,platform,plan.Format,purpose,files,string.Join("\n",errors));
        history.Insert(0,entry);
        Atomic(Index(b),JsonSerializer.Serialize(history,Json));
        if(errors.Count>0)
            throw new BackupAttemptException((files.Count==0?"Копия не создана.":"Создано частично. Файлы сохранены:\n"+string.Join("\n",files.Select(x=>x.Path)))+
                "\n"+entry.Error+"\nСтарые копии не удалялись.",exportFailure);
        if(purpose is "План" or Scheduled && plan.Keep>0)
        {
            progress?.Report(new("Проверка лимита хранения"));
            var warnings=new List<string>();
            Prune(history,plan,warnings);
            Atomic(Index(b),JsonSerializer.Serialize(history,Json));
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
