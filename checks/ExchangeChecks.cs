using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Starter;
using static Starter.Paths;

static class ExchangeChecks
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        Console.WriteLine("OK  "+name);
    }

    public static void LocalPreview()
    {
        // Inspect only. No production profile, passwords or addresses are written or logged.
        var original=Path.Combine(Environment.CurrentDirectory,"..","Original","SMSettings",Environment.UserName,"v8config.smc");
        var source=V8List.Open(Standard);
        var old=LegacyData.Read(original);
        var preview=new Exchange(new Library(),source,settings:old);
        Console.WriteLine($"1C: {source.Bases.Count}, old profiles: {old.Profiles.Count}, matches: {preview.Rows.Count(x=>x.Extra!=null)}, scripts: {old.Scripts.Count}");
        var snapshot=Directory.EnumerateFiles(Path.Combine(Environment.CurrentDirectory,"..","Original","SMSettings"),"*.v8sx",SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if(snapshot!=null)Console.WriteLine($"V8SX: {V8List.Open(snapshot).Bases.Count} connections");
    }

    public static void Run()
    {
        var dir=Directory.CreateDirectory(Full("exchange")).FullName;
        var file=Path.Combine(dir,"ibases.v8i");
        var id=Guid.NewGuid();
        var other=Guid.NewGuid();
        var shared=Guid.NewGuid();
        string text=$"""
            ; keep this comment
            [Резерв]
            Folder=/
            ID={Guid.NewGuid()}
            [Учёт]
            ID={id}
            Connect=File="C:\Базы\Отчёты; 2026";
            Folder=/Рабочие
            App=ThinClient
            AppArch=x86_64
            Version=8.5
            Custom=1
            AdditionalParameters=/Debug
            [Другой вход]
            ID={other}
            Connect=File="C:\Базы\Отчёты; 2026";
            Version=8.3
            [Общая база]
            ID={shared}
            Connect=Srvr="host:1541";Ref="main";
            External=1
            [Web]
            Connect=ws="http://example.invalid";
            """;
        File.WriteAllText(file,text,new UTF8Encoding(true));
        var bytes=File.ReadAllBytes(file);
        var doc=V8List.Open(file);
        var first=doc.Bases.Single(b=>b.Id==id);
        Check(first.Bits=="x64" && first.Client=="Тонкий клиент" && first.Folder.EndsWith("Отчёты; 2026") && doc.Groups.Contains("Резерв"),"V8I fields and empty groups");
        var start=new Library();
        var current=Clone(first);
        current.Kind=BaseKind.Production;
        current.Favorite=true;
        current.Name="Мой профиль";
        current.Options="/C private_option";
        current.BackupPlans.Add(new BackupPlan());
        var local=new Base{Name="Локальная",Folder=@"data\base",Group=@"Local\Копии",Bits="x86"};
        start.Bases.AddRange([current,local]);
        using var vault=new Vault();
        vault.Unlock(start,"test-secret");
        vault.Seal(current,new Accounts{Enterprise=new Login{Name="kept",Password="kept_password"}});
        var input=new Exchange(start,doc);
        Check(input.Rows.Single(c=>c.Item?.Id==other).Kind==ExchangeKind.Profile && input.Rows.Single(c=>c.Item?.Id==id).Kind==ExchangeKind.Update,"profile collision and update");
        Library merged=input.ImportInto(start,input.Rows.Where(x=>x.Enabled).ToArray(),false,vault,_=>throw new Exception());
        var kept=merged.Bases.Single(x=>x.Id==id);
        Check(merged.Bases.Count==5 && merged.Bases.Single(x=>x.IsWeb).WebUrl=="http://example.invalid/" &&
            merged.Bases.Any(x=>x.Id==local.Id) && kept.Name=="Учёт" && kept.Favorite &&
            kept.Kind==BaseKind.Production && kept.Options==current.Options && kept.BackupPlans.Count==1 &&
            vault.Open(kept).Enterprise.Password=="kept_password" && merged.Groups.Contains("Резерв"),"merge retains protection, favorites, encrypted login, groups and local-only entries");
        Check(!new Exchange(merged,doc).Rows.Any(r=>r.Enabled),"second import is idempotent");
        var collision=Clone(start);
        collision.Bases[0].Folder="another-folder";
        var conflict=new Exchange(collision,doc);
        Check(conflict.Rows.Any(r=>!r.Enabled) && File.ReadAllBytes(file).SequenceEqual(bytes),"different address for same ID blocked without writes");
        try {doc.Write([local],[]);throw new Exception("unexpected write");}catch(InvalidOperationException){}
        var common=new Exchange(new(),doc,shared:true);
        var localCopy=common.ImportInto(new(),common.Rows.Where(x=>x.Enabled).ToArray(),false,vault,_=>throw new Exception());
        Check(localCopy.Bases.All(x=>x.FromCommonList),"read-only origin tracked");
        var cfg=Path.Combine(dir,"1CEStart.cfg");
        File.WriteAllText(cfg,"CommonInfoBases=ibases.v8i\nCommonCfgLocation=shared.cfg");
        File.WriteAllText(Path.Combine(dir,"shared.cfg"),"CommonCfgLocation=1CEStart.cfg\nCommonInfoBases=common.v8i");
        Check(V8List.Common([cfg]).Count==2,"relative common sources and cycle handling");

        var output=new Exchange(start,V8List.Open(file,true),true);
        var backup=output.Export(output.Rows.Where(r=>r.Enabled).ToArray());
        var written=File.ReadAllText(file);
        Check(backup!=null && File.ReadAllBytes(backup).SequenceEqual(bytes) && written.Contains("Custom=1") &&
            written.Contains("AdditionalParameters=/Debug") && written.Contains("keep this comment") && written.Contains("example.invalid") &&
            !written.Contains("kept") && !written.Contains("private_option") && written.Contains("[Мой профиль]") &&
            written.Contains(Full(local.Folder)) && written.Contains("External=1"),"atomic export with exact backup, unknown fields and no Starter secrets");
        var reopened=V8List.Open(file);
        Check(reopened.Bases.Count==5 && reopened.Groups.Contains(@"Local\Копии") && reopened.Bases.Single(b=>b.Id==local.Id).Bits=="x86","reopen exported V8I");
        var stale=V8List.Open(file,true);
        File.AppendAllText(file,"\n; concurrent change");
        try {stale.Write([],["New"]);throw new Exception("stale write");}catch(IOException){}
        Check(File.ReadAllText(file).EndsWith("concurrent change"),"concurrent update protected");
        var duplicate=V8List.FromBytes(Encoding.UTF8.GetBytes(text.Replace(other.ToString(),id.ToString())));
        Check(duplicate.Blocked.Contains(id) && duplicate.Bases.All(b=>b.Id!=id),"duplicate ID rejected");

        var smc=Path.Combine(dir,"v8config.smc");
        File.WriteAllText(smc,$"[{id}]\nEntUser=legacy\nEntPassword=opaque\nCfgUser=designer\nCfgPassword=otheropaque\nLaunchDate=12.10.2025 16:02:21\nFavorite=1\nBackupScriptID=A1");
        var scripts=Directory.CreateDirectory(Path.Combine(dir,"BackupScripts"));
        File.WriteAllText(Path.Combine(scripts.FullName,"a.bks"),"[INFO]\nName=Мой DT\n[FILE]\nID=A1\nFormatId=0\nFName={IBName}_{Date4}\n[TARGET]\nUseLocalFolder1=1\nLocalFolder1=Мои копии");
        File.WriteAllText(Path.Combine(scripts.FullName,"b.bks"),"[INFO]\nName=Архив 7Zip\n[FILE]\nID=B1\nFormatId=2\nFName={IBName}_{Date4}");
        File.WriteAllText(Path.Combine(scripts.FullName,"c.bks"),"[INFO]\nName=Мой RAR\n[FILE]\nID=C1\nFormatId=3\nFName={IBName}_{Date4}");
        var sm14=new Exchange(start,doc,settings:LegacyData.Read(smc));
        var from14=sm14.ImportInto(start,sm14.Rows.ToArray(),true,vault,_=>{});
        var item=from14.Bases.Single(x=>x.Id==id);
        var account=vault.Open(item);
        Check(item.BackupPlans.Any(p=>p.Format=="7z") && item.BackupPlans.Any(p=>p.Format=="RAR"),"1.4 archive scenarios");
        Check(account.Enterprise.Name=="kept" && account.Enterprise.Password=="kept_password" && account.Designer.Name=="designer" &&
            account.Designer.Password=="" && item.PasswordsToEnter==PasswordHint.Designer &&
            item.LastUsed?.Year==2025 && item.BackupPlans.Any(p=>p.Name=="Мой DT") && !JsonSerializer.Serialize(from14).Contains("designer"),
            "1.4 migration adds missing logins, keeps existing password and imports BKS");
        var profile=new {EnterpriseUser="test20",EnterprisePassword="cipher",UseEnterpriseLogin=true,
            StorageDir="repo",StorageUser="storage",UseStorage=true,Favorite=true,ExtraArgs="/Debug",
            LastLaunch="2026-06-02T10:20:00",BackupScriptId="B2",Arch="X64",DoubleClick="Designer"};
        var profiles=new Dictionary<Guid,object>{{other,profile}};
        var settings=Path.Combine(dir,"settings.json");
        File.WriteAllText(settings,JsonSerializer.Serialize(new{Bases=profiles,BackupScripts=new[]{
            new{Id="B2",Name="Mirror",Format="Dt",FileNameTemplate="{IBName}_{Date}",Targets=new[]{"Slot1","Slot2"},KeepLast=5},
            new{Id="B3",Name="7z",Format="SevenZip",FileNameTemplate="{IBName}",Targets=new[]{"Slot1"},KeepLast=2},
            new{Id="B4",Name="RAR",Format="Rar",FileNameTemplate="{IBName}",Targets=new[]{"Slot1"},KeepLast=2}}}));
        var sm20=new Exchange(start,doc,settings:LegacyData.Read(settings));
        var from20=sm20.ImportInto(start,sm20.Rows.ToArray(),true,vault,_=>{});
        var modern=from20.Bases.Single(x=>x.Id==other);
        Check(modern.Favorite && modern.OpenDesigner && modern.Options=="/Debug" && modern.LastUsed?.Year==2026 &&
            modern.Repository=="repo" && vault.Open(modern).Repository.Name=="storage" &&
            BackupPlan.Active(modern).Keep==5 && BackupPlan.Active(modern).Folders.Count==2 &&
            modern.BackupPlans.Any(p=>p.Format=="7z") && modern.BackupPlans.Any(p=>p.Format=="RAR") &&
            modern.PasswordsToEnter==PasswordHint.Enterprise && !JsonSerializer.Serialize(modern).Contains("test20"),"2.0 settings including repository and scenario");
        var zipPath=Path.Combine(dir,"archive.zip");
        using(var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create))
        {
            using(var entry=zip.CreateEntry("ibases.v8i").Open())entry.Write(bytes);
            using(var entry=zip.CreateEntry("extras.json").Open())JsonSerializer.Serialize(entry,profiles);
        }
        var archive=LegacyData.Read(zipPath);
        Check(archive.Embedded?.Bases.Count==4 && archive.Profiles.ContainsKey(other),"2.0 ZIP snapshot without extracting files");
        string oldSnapshot=Path.Combine(dir,"old.v8sx");
        File.Copy(zipPath,oldSnapshot);
        Check(V8List.Open(oldSnapshot).Bases.Count==4,"1.4 v8sx as read-only address source");
    }
}
