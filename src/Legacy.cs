using System.Globalization;
using System.IO.Compression;

namespace Starter;

[Flags]
public enum PasswordHint { None=0,Enterprise=1,Designer=2,Repository=4 }

sealed record ScriptSpec(string Id,string Name,string Format,string Template,string[] Targets,int Keep);

sealed class LegacyProfile
{
    public string Enterprise="",Designer="",StorageUser="",StorageDir="",Note="",Options="",Epf="",Exe="";
    public string Folder="",Prefix="",Selected="",Bits="",Client="",Version="";
    public PasswordHint Passwords;
    public DateTime? Last;
    public bool Favorite,Windows,DesignerDefault;

    public static string Roles(PasswordHint hint)=>string.Join(", ",new[]{
        hint.HasFlag(PasswordHint.Enterprise)?"Предприятие":"",
        hint.HasFlag(PasswordHint.Designer)?"Конфигуратор":"",
        hint.HasFlag(PasswordHint.Repository)?"хранилище":""
    }.Where(x=>x!=""));

    public bool HasLogins=>Enterprise!="" || Designer!="" || StorageUser!="";
    public void MergeLogins(Base b,Vault vault)
    {
        if(!HasLogins)return;
        var accounts=vault.Open(b);
        bool changed=false;
        void Fill(Login login,string user,PasswordHint role)
        {
            if(user=="" || login.Name!="" || login.Password!="")return;
            login.Name=user;
            b.PasswordsToEnter|=Passwords & role;
            changed=true;
        }
        Fill(accounts.Enterprise,Enterprise,PasswordHint.Enterprise);
        if(b.IsWeb){if(changed)vault.Seal(b,accounts);return;}
        Fill(accounts.Designer,Designer,PasswordHint.Designer);
        if(b.Repository=="" && accounts.Repository.Name=="" && accounts.Repository.Password=="")b.Repository=StorageDir;
        if(StorageDir!="" && b.Repository.Equals(StorageDir,StringComparison.OrdinalIgnoreCase))
            Fill(accounts.Repository,StorageUser,PasswordHint.Repository);
        if(changed)vault.Seal(b,accounts);
    }

    public void MergeSettings(Base b,List<ScriptSpec> scripts,List<string> skipped,string standardOptions)
    {
        b.Favorite|=Favorite;
        if(b.LastUsed==null || Last>b.LastUsed)b.LastUsed=Last;
        if(b.Description=="")b.Description=Note;
        if(!b.IsWeb && b.Repository=="" && b.Cipher==null)b.Repository=StorageDir;
        if(b.Bits=="Авто" && Bits!="")b.Bits=Bits;
        if(!b.IsWeb && b.Client=="Авто" && Client!="")b.Client=Client;
        if(!b.IsWeb)b.OpenDesigner|=DesignerDefault;
        if(b.Cipher==null)b.WindowsAuth|=Windows;
        if(b.Release=="")b.Release=Version;
        if(!b.IsWeb && b.Processing=="")b.Processing=Epf;
        if(b.Platform=="" && Regex.IsMatch(Exe,@"(?i)(^|[\\/])1cv8c?\.exe$") &&
            (!b.IsWeb || Path.GetFileName(Exe).Equals("1cv8c.exe",StringComparison.OrdinalIgnoreCase)))b.Platform=Exe;
        var argsText=Options==""?standardOptions:Options;
        if(b.Options=="" && argsText!="")
        {
            try
            {
                var args=Launch.Parse(argsText);
                if(args.Any(x=>Regex.IsMatch(x,@"(?i)^[-/](N|WA|WS|ConfigurationRepository|Execute|Dump|Load|Restore|IBConnectionString|UpdateDBCfg|CreateInfoBase)")))
                    throw new InvalidDataException();
                b.Options=argsText;
            }
            catch(InvalidDataException){skipped.Add("Параметры запуска требуют ручного переноса");}
        }
        if(b.IsWeb)return;
        if(b.BackupDir=="Backups" && Folder!="")b.BackupDir=Folder;
        if(b.Prefix=="")b.Prefix=Prefix;
        foreach(var script in scripts)
        {
            if(b.Remote && BackupPlan.IsArchive(script.Format))continue;
            var folders=script.Targets.DefaultIfEmpty("").Select(v=>string.IsNullOrWhiteSpace(v)?b.BackupDir:v)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            var plan=new BackupPlan{Name=script.Name,Format=script.Format,Prefix=b.Prefix,Folders=folders,
                Template=script.Template,Keep=script.Keep};
            if(b.BackupPlans.Any(x=>x.Name.Equals(plan.Name,StringComparison.OrdinalIgnoreCase)))continue;
            try {plan.Validate(b);}
            catch(Exception ex) when(ex is InvalidDataException or ArgumentException or NotSupportedException or IOException)
            { skipped.Add("Пропущен сценарий «"+script.Name+"»");continue; }
            b.BackupPlans.Add(plan);
            if(b.SelectedPlan==null && script.Id.Equals(Selected,StringComparison.OrdinalIgnoreCase))
            {
                b.SelectedPlan=plan.Id;
                b.Format=plan.Format;
                b.BackupDir=plan.Folders[0];
            }
        }
    }
}

sealed class LegacyData
{
    public Dictionary<Guid,LegacyProfile> Profiles {get;}=[];
    public List<ScriptSpec> Scripts {get;}=[];
    public List<string> Warnings {get;}=[];
    public V8List? Embedded;

    public static LegacyData Read(string file)
    {
        var data=new LegacyData();
        switch(Path.GetExtension(file).ToLowerInvariant())
        {
            case ".smc":data.Load14(file);break;
            case ".json":data.Load20(File.ReadAllText(file),false);break;
            case ".zip":
                using(var zip=ZipFile.OpenRead(file))
                {
                    data.Embedded=V8List.FromBytes(V8List.ReadEntry(zip,"ibases.v8i"));
                    data.Load20(Encoding.UTF8.GetString(V8List.ReadEntry(zip,"extras.json")).TrimStart('\uFEFF'),true);
                }
                break;
            default:throw new InvalidDataException("Выберите v8config.smc, settings.json или ZIP StartManager.");
        }
        if(data.Profiles.Count==0 && data.Embedded==null)throw new InvalidDataException("В файле не найдены настройки баз StartManager.");
        return data;
    }

    void Load14(string file)
    {
        foreach(var s in IniPart.Read(File.ReadAllText(file)))
        {
            if(!Guid.TryParse(s.Name,out var id) || id==Guid.Empty)continue;
            string User(string name,string flag)=>s.Get(flag)=="0"?"":s.Get(name);
            var p=new LegacyProfile{
                Enterprise=User("EntUser","UserLoginEnt"),Designer=User("CfgUser","UserLoginCnf"),
                StorageUser=User("StorageUser","UserStorage"),StorageDir=s.Get("StorageDir"),
                Favorite=s.Yes("Favorite"),Windows=s.Yes("OSAuthentication"),Note=s.Get("Note"),
                Folder=s.Get("BackupFolder"),Prefix=s.Get("BackupPrefix"),Selected=s.Get("BackupScriptID"),
                Bits=s.Yes("x64Bit")?"x64":"",Exe=s.Yes("V8UseAppFile")?s.Get("V8AppFile"):"",
                Epf=s.Get("EpfFile"),Version=s.Get("ConfigVersion"),Options=s.Get("AdditionalParameters")
            };
            if(s.Get("EntPassword")!="")p.Passwords|=PasswordHint.Enterprise;
            if(s.Get("CfgPassword")!="")p.Passwords|=PasswordHint.Designer;
            if(s.Get("StoragePassword")!="")p.Passwords|=PasswordHint.Repository;
            if(DateTime.TryParse(s.Get("LaunchDate"),CultureInfo.GetCultureInfo("ru-RU"),DateTimeStyles.None,out var date))
                p.Last=date;
            Profiles[id]=p;
        }
        var folder=Path.Combine(Path.GetDirectoryName(file)!,"BackupScripts");
        if(!Directory.Exists(folder))return;
        foreach(var script in Directory.EnumerateFiles(folder,"*.bks"))
        {
            var parts=IniPart.Read(File.ReadAllText(script));
            string Read(string section,string key)=>parts.FirstOrDefault(x=>x.Name.Equals(section,StringComparison.OrdinalIgnoreCase))?.Get(key)??"";
            string name=Read("INFO","Name");
            string format=Read("FILE","FormatId") switch
            {
                "0"=>"DT","1"=>"CF","2"=>Regex.IsMatch(name,@"7[\s-]*z",RegexOptions.IgnoreCase)?"7z":"ZIP","3"=>"RAR",_=>""
            };
            if(format=="" || (int.TryParse(Read("ARCHIVE","SplitVolume"),out var volume) && volume>0))
            {Warnings.Add("Не поддерживается сценарий «"+name+"»");continue;}
            var targets=Enumerable.Range(1,3).Where(i=>Read("TARGET","UseLocalFolder"+i)=="1")
                .Select(i=>Read("TARGET","LocalFolder"+i)).ToArray();
            Scripts.Add(new(Read("FILE","ID"),name,format,Read("FILE","FName"),targets,0));
        }
    }

    void Load20(string text,bool archive)
    {
        using var doc=JsonDocument.Parse(text);
        var root=doc.RootElement;
        static string Get(JsonElement s,string key)=>s.TryGetProperty(key,out var value)?value.ToString():"";
        static bool Yes(JsonElement s,string key)=>Get(s,key) is "True" or "true" or "1";
        var profiles=archive?root:root.GetProperty("Bases");
        foreach(var prop in profiles.EnumerateObject())
        {
            if(!Guid.TryParse(prop.Name,out var id) || id==Guid.Empty)continue;
            var s=prop.Value;
            string Read(string key)=>Get(s,key);
            string User(string key,string flag)=>Read(flag) is "0" or "False"?"":Read(key);
            var p=new LegacyProfile{
                Enterprise=User("EnterpriseUser","UseEnterpriseLogin"),Designer=User("DesignerUser","UseDesignerLogin"),
                StorageUser=User("StorageUser","UseStorage"),StorageDir=Read("StorageDir"),
                Favorite=Yes(s,"Favorite"),Windows=Yes(s,"OsAuthentication"),Note=Read("Note"),
                Options=Read("ExtraArgs"),DesignerDefault=Read("DoubleClick") is "Designer" or "1",
                Bits=Read("Arch") switch{"X64" or "1"=>"x64","X86" or "2"=>"x86",_=>""},
                Client=Read("ThickMode") switch{"Managed" or "1"=>"Толстый клиент (УП)","Ordinary" or "2"=>"Толстый клиент (ОП)",_=>""},
                Exe=Read("ExePath"),Epf=Read("ExternalProcessing"),
                Folder=Read("BackupFolder"),Prefix=Read("BackupPrefix"),Selected=Read("BackupScriptId")
            };
            if(p.Folder=="")p.Folder=Get(root,"DefaultBackupFolder");
            if(Read("EnterprisePassword")!="")p.Passwords|=PasswordHint.Enterprise;
            if(Read("DesignerPassword")!="")p.Passwords|=PasswordHint.Designer;
            if(Read("StoragePassword")!="")p.Passwords|=PasswordHint.Repository;
            if(Yes(s,"PasswordNeedsReentry"))
            {
                if(p.Enterprise!="")p.Passwords|=PasswordHint.Enterprise;
                if(p.Designer!="")p.Passwords|=PasswordHint.Designer;
                if(p.StorageUser!="")p.Passwords|=PasswordHint.Repository;
            }
            if(DateTime.TryParse(Read("LastLaunch"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var last))
                p.Last=last.Kind==DateTimeKind.Utc?last.ToLocalTime():last;
            Profiles[id]=p;
        }
        if(archive || !root.TryGetProperty("BackupScripts",out var scripts))return;
        foreach(var s in scripts.EnumerateArray())
        {
            string name=Get(s,"Name");
            var format=Get(s,"Format").ToUpperInvariant() switch
            {
                "DT" or "0"=>"DT","CF" or "1"=>"CF","ZIP" or "2"=>"ZIP",
                "SEVENZIP" or "7Z" or "3"=>"7z","RAR" or "4"=>"RAR",_=>""
            };
            if(format=="" || Yes(s,"WholeFolder") || (int.TryParse(Get(s,"SplitVolumeMb"),out var volume) && volume>0))
            {Warnings.Add("Не поддерживается сценарий «"+name+"»");continue;}
            var targets=s.TryGetProperty("Targets",out var values)?values.EnumerateArray().Select(x=>x.ToString()).ToArray():[];
            if(!int.TryParse(Get(s,"KeepLast"),out int keep))keep=0;
            string template=Get(s,"FileNameTemplate");
            Scripts.Add(new(Get(s,"Id"),name,format,template==""?"{Prefix}_{IBName}_{Date4}":template,targets,keep));
        }
    }
}
