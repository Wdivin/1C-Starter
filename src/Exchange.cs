namespace Starter;

enum ExchangeKind { Add, Update, Profile, Group, Legacy, Conflict }
record Change(ExchangeKind Kind,string Title,string Details,Base? Item=null,LegacyProfile? Extra=null)
{
    public bool Enabled=>Kind!=ExchangeKind.Conflict;
    public string State=>Kind switch
    {
        ExchangeKind.Add=>"Добавить",ExchangeKind.Update=>"Изменить",ExchangeKind.Profile=>"Другой ID",
        ExchangeKind.Group=>"Новая группа",ExchangeKind.Legacy=>"Настройки",_=>"Конфликт"
    };
}

sealed class Exchange
{
    public readonly List<Change> Rows=[];
    public readonly List<string> Notes=[];
    readonly V8List document;
    readonly bool export;
    readonly LegacyData? legacy;

    static bool Same(Base x,Base y)=>string.Equals(x.Key,y.Key,StringComparison.OrdinalIgnoreCase);
    static string Details(Base b)=>$"{b.Name} · {(b.Group==""?"Корень":b.Group)} · {b.Version} · {(b.IsWeb?b.ActionTitle(false):b.Client)} · {b.Bits}\n{b.Address}";

    public Exchange(Library list,V8List file,bool outgoing=false,bool shared=false,LegacyData? settings=null)
    {
        document=file;
        export=outgoing;
        legacy=settings;
        Notes.AddRange(file.Warnings);
        if(legacy!=null)Notes.AddRange(legacy.Warnings);
        var incoming=export?list.Bases:file.Bases;
        var target=export?file.Bases:list.Bases;
        var ids=target.ToDictionary(x=>x.Id);
        var keys=target.ToLookup(x=>x.Key,StringComparer.OrdinalIgnoreCase);
        var groupSet=(export?file.Groups:list.Groups).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups=(export?list.Groups:file.Groups).Distinct(StringComparer.OrdinalIgnoreCase);
        if(legacy==null || legacy.Embedded!=null)
            foreach(var group in groups.Where(g=>g!="" && !groupSet.Contains(g)))
                Rows.Add(new(ExchangeKind.Group,group,"Добавится группа «"+group+"»."));
        if(!export && legacy!=null && legacy.Embedded==null)
        {
            // Settings files contain IDs only. The portable list can provide a missing connection.
            incoming=file.Bases.Where(b=>legacy.Profiles.ContainsKey(b.Id)).ToList();
            var known=incoming.Select(b=>b.Id).ToHashSet();
            incoming.AddRange(list.Bases.Where(b=>legacy.Profiles.ContainsKey(b.Id) && !known.Contains(b.Id) && !file.Blocked.Contains(b.Id)));
        }
        if(legacy!=null)
        {
            int missing=legacy.Profiles.Keys.Except(incoming.Select(x=>x.Id)).Count();
            if(missing>0)Notes.Add($"Нет привязки по ID для {missing} записей. Выберите соответствующий файл .v8i.");
        }

        var sourceKeys=incoming.ToLookup(x=>x.Key,StringComparer.OrdinalIgnoreCase);
        foreach(var item in incoming)
        {
            var b=Clone(item);
            var extra=legacy?.Profiles.GetValueOrDefault(b.Id);
            ids.TryGetValue(b.Id,out var old);
            void Conflict(string reason)=>Rows.Add(new(ExchangeKind.Conflict,b.Name,reason+"\n"+Details(b)));
            if(export && (b.FromCommonList || file.External.Contains(b.Id) || file.Blocked.Contains(b.Id) || file.Generated.Contains(b.Id)))
            {Conflict("Внешняя запись или неоднозначный ID. Запись в 1С заблокирована.");continue;}
            if(old!=null && !Same(old,b))
            {
                Conflict("Один ID, разные подключения. Сначала проверьте адрес в свойствах.\nВ приёмнике: "+old.Address+"\nИсточник:");
                continue;
            }
            bool separate=old==null && (keys.Contains(b.Key) || sourceKeys[b.Key].Count()>1);
            if(export && target.Any(x=>x.Id!=b.Id && x.Name.Equals(b.Name,StringComparison.OrdinalIgnoreCase)))
            {Conflict("Имя уже используется другим профилем в 1С. Задайте уникальное имя.");continue;}
            var kind=old==null?(separate?ExchangeKind.Profile:ExchangeKind.Add):ExchangeKind.Update;
            string detail=old==null?Details(b):"Сейчас: "+Details(old)+"\nПосле: "+Details(b);
            if(export && b.IsFile)detail+="\nПуть для 1С: "+b.Location();
            if(separate)detail+="\nТот же адрес, другой ID — добавится отдельный профиль.";
            if(!export)
            {
                if(old!=null)
                {
                    // Preserve Starter-only fields and all encrypted credentials.
                    b=Clone(old);
                    if(legacy==null || legacy.Embedded!=null)
                    {
                        b.Name=item.Name;b.Group=item.Group;b.Version=item.Version;b.Bits=item.Bits;
                        if(V8List.App(old)!=V8List.App(item))b.Client=item.Client;
                    }
                    else if(b.Group=="")b.Group=item.Group;
                    if(shared || file.External.Contains(item.Id))b.FromCommonList=true;
                }
                else b.FromCommonList=shared || file.External.Contains(item.Id);
                if(extra!=null)
                {
                    var ignored=new List<string>();
                    int count=b.BackupPlans.Count;
                    extra.MergeSettings(b,legacy!.Scripts,ignored,file.LaunchOptions.GetValueOrDefault(b.Id,""));
                    detail=old==null?Details(b):"Сейчас: "+Details(old)+"\nПосле: "+Details(b);
                    if(separate)detail+="\nОтдельный профиль того же подключения.";
                    if(old!=null)kind=ExchangeKind.Legacy;
                    detail+="\n"+string.Join(" · ",new[]{
                        extra.Favorite?"Избранное":"",extra.Last?.ToString("dd.MM.yyyy HH:mm")??"",
                        extra.HasLogins?"Логины":"",b.Repository!=""?"Хранилище: "+b.Repository:"",
                        $"Сценариев добавится: {b.BackupPlans.Count-count}"}.Where(x=>x.Length>0));
                    if(b.Platform!="")detail+="\nEXE: "+b.Platform;
                    if(b.Processing!="")detail+="\nОбработка: "+b.Processing;
                    if(b.Options!="" && b.Options!=old?.Options)detail+="\nПараметры: "+ImportReview.Display(b.Options);
                    if(b.BackupPlans.Count>count)
                        detail+="\n"+string.Join("\n",b.BackupPlans.Skip(count).Select(p=>p.Name+" · "+string.Join(", ",p.Folders)));
                    if(extra.Passwords!=0)detail+="\nПароли для повторного ввода: "+LegacyProfile.Roles(extra.Passwords);
                    if(ignored.Count>0)detail+="\n"+string.Join("\n",ignored);
                    if(!extra.HasLogins && old!=null && JsonSerializer.Serialize(old)==JsonSerializer.Serialize(b))continue;
                }
            }
            if(extra==null && old!=null && old.Name==b.Name && old.Group==b.Group && old.Version==b.Version &&
                V8List.App(old)==V8List.App(b) && old.Bits==b.Bits && (export || old.FromCommonList==b.FromCommonList))continue;
            detail+="\nID: "+b.Id;
            Rows.Add(new(kind,b.Name,detail,b,extra));
        }
    }

    public Library ImportInto(Library list,Change[] selected,bool logins,Vault vault,Action<Library> unlock)
    {
        if(export)throw new InvalidOperationException();
        Validate(selected);
        var result=Clone(list);
        if(logins && selected.Any(c=>c.Extra?.HasLogins==true))unlock(result);
        foreach(var c in selected)
        {
            if(c.Kind==ExchangeKind.Group){result.Groups.Add(c.Title);continue;}
            var b=Clone(c.Item!);
            if(logins)c.Extra?.MergeLogins(b,vault);
            int i=result.Bases.FindIndex(x=>x.Id==b.Id);
            if(i<0)result.Bases.Add(b);else result.Bases[i]=b;
        }
        result.Validate();
        return result;
    }

    void Validate(Change[] selected)
    {
        if(selected.Length==0 || selected.Any(x=>!x.Enabled || !Rows.Contains(x)))
            throw new InvalidOperationException("Отметьте строки для переноса.");
    }

    public string? Export(Change[] selected)
    {
        if(!export || legacy!=null)throw new InvalidOperationException();
        Validate(selected);
        return document.Write(selected.Select(x=>x.Item).OfType<Base>(),selected.Where(x=>x.Kind==ExchangeKind.Group).Select(x=>x.Title));
    }
}
